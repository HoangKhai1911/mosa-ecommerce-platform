import { getCurrentLanguage } from "@/lib/locale";
export const API_URL = (process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:3001/api").replace(/\/$/, "");

/** "staff" covers platform admins and store staff; each storefront has its own customer session. */
export type Scope = "staff" | "shopper" | `shop:${string}`;

type Tokens = { accessToken: string; refreshToken: string };

const errorForStatus = (status: number) => {
  if (status === 400 || status === 422) return "Some information is invalid. Please review the form and try again.";
  if (status === 401) return "Your session may have expired. Please sign in again.";
  if (status === 403) return "You do not have permission to perform this action.";
  if (status === 404) return "The requested resource could not be found.";
  if (status === 409) return "This action conflicts with the current state. Refresh the page and try again.";
  if (status === 429) return "Too many requests. Please wait a moment and try again.";
  if (status >= 500) return "A server error occurred. Please try again later.";
  return `Request failed (${status}). Please try again.`;
};

const vietnameseErrorForStatus = (status: number) => {
  if (status === 400 || status === 422) return "Một số thông tin chưa hợp lệ. Vui lòng kiểm tra biểu mẫu và thử lại.";
  if (status === 401) return "Phiên đăng nhập có thể đã hết hạn. Vui lòng đăng nhập lại.";
  if (status === 403) return "Bạn không có quyền thực hiện thao tác này.";
  if (status === 404) return "Không tìm thấy tài nguyên được yêu cầu.";
  if (status === 409) return "Thao tác này xung đột với trạng thái hiện tại. Vui lòng tải lại trang và thử lại.";
  if (status === 429) return "Bạn đã gửi quá nhiều yêu cầu. Vui lòng đợi một chút rồi thử lại.";
  if (status >= 500) return "Đã xảy ra lỗi máy chủ. Vui lòng thử lại sau.";
  return `Yêu cầu thất bại (${status}). Vui lòng thử lại.`;
};
const errorForCurrentLanguage = (status: number) => getCurrentLanguage() === "vi" ? vietnameseErrorForStatus(status) : errorForStatus(status);

const containsVietnameseDiacritics = (value: string) => /[À-ỹĐđ]/.test(value);

export class ApiError extends Error {
  status: number;
  constructor(status: number, message: string) {
    super(message);
    this.status = status;
  }
}

// NOTE: tokens live in localStorage for this phase. Production hardening (phase 5) moves them to httpOnly cookies behind a BFF.
const key = (scope: Scope) => `ecom.session.${scope}`;

export function getTokens(scope: Scope): Tokens | null {
  if (typeof window === "undefined") return null;
  try {
    const raw = window.localStorage.getItem(key(scope));
    return raw ? (JSON.parse(raw) as Tokens) : null;
  } catch {
    return null;
  }
}

export function setTokens(scope: Scope, t: Tokens | null) {
  try {
    if (t) window.localStorage.setItem(key(scope), JSON.stringify(t));
    else window.localStorage.removeItem(key(scope));
    window.dispatchEvent(new CustomEvent("ecom-session", { detail: scope }));
  } catch {
    /* storage blocked: the user simply stays signed out */
  }
}

async function readError(res: Response): Promise<string> {
  try {
    const body = await res.json();
    const errors = body?.errors as Record<string, string[]> | undefined;
    const first = errors ? Object.values(errors).flat()[0] : undefined;
    const message = first ?? body?.title;
    // Keep the interface language consistent when an API response is still localized in Vietnamese.
    if (typeof message === "string" && containsVietnameseDiacritics(message) && getCurrentLanguage() === "en") return errorForStatus(res.status);
    if (typeof message === "string" && containsVietnameseDiacritics(message) && getCurrentLanguage() === "vi") return message;
    return message ?? errorForCurrentLanguage(res.status);
  } catch {
    return errorForCurrentLanguage(res.status);
  }
}

const refreshing = new Map<Scope, Promise<boolean>>();

async function refresh(scope: Scope): Promise<boolean> {
  const existing = refreshing.get(scope);
  if (existing) return existing;
  const p = (async () => {
    const t = getTokens(scope);
    if (!t) return false;
    try {
      const res = await fetch(`${API_URL}/auth/refresh`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "Accept-Language": getCurrentLanguage() },
        body: JSON.stringify({ refreshToken: t.refreshToken }),
      });
      if (!res.ok) {
        setTokens(scope, null);
        return false;
      }
      setTokens(scope, (await res.json()) as Tokens);
      return true;
    } catch {
      return false;
    } finally {
      refreshing.delete(scope);
    }
  })();
  refreshing.set(scope, p);
  return p;
}

type Opts = { method?: string; body?: unknown; auth?: boolean; headers?: Record<string, string> };

export async function api<T = unknown>(scope: Scope, path: string, opts: Opts = {}): Promise<T> {
  const doFetch = () => {
    const headers: Record<string, string> = { "Accept-Language": getCurrentLanguage(), ...(opts.headers ?? {}) };
    if (opts.body !== undefined) headers["Content-Type"] = "application/json";
    const t = opts.auth === false ? null : getTokens(scope);
    if (t) headers.Authorization = `Bearer ${t.accessToken}`;
    return fetch(`${API_URL}${path}`, {
      method: opts.method ?? (opts.body !== undefined ? "POST" : "GET"),
      headers,
      body: opts.body !== undefined ? JSON.stringify(opts.body) : undefined,
    });
  };

  let res = await doFetch();
  if (res.status === 401 && opts.auth !== false && getTokens(scope) && (await refresh(scope))) res = await doFetch();
  if (!res.ok) throw new ApiError(res.status, await readError(res));
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

export const get = <T,>(scope: Scope, path: string) => api<T>(scope, path);
export const post = <T,>(scope: Scope, path: string, body?: unknown) => api<T>(scope, path, { method: "POST", body: body ?? {} });
export const put = <T,>(scope: Scope, path: string, body: unknown) => api<T>(scope, path, { method: "PUT", body });
export const patch = <T,>(scope: Scope, path: string, body: unknown) => api<T>(scope, path, { method: "PATCH", body });
export const del = <T,>(scope: Scope, path: string) => api<T>(scope, path, { method: "DELETE" });

export async function logout(scope: Scope) {
  const t = getTokens(scope);
  setTokens(scope, null);
  if (t) {
    try {
      await fetch(`${API_URL}/auth/logout`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "Accept-Language": getCurrentLanguage() },
        body: JSON.stringify({ refreshToken: t.refreshToken }),
      });
    } catch {
      /* the local session is already gone */
    }
  }
}

/** Uploads a multipart form (the browser sets the boundary, so no Content-Type header here). */
export async function upload<T = unknown>(scope: Scope, path: string, form: FormData): Promise<T> {
  const doFetch = () => {
    const t = getTokens(scope);
    return fetch(`${API_URL}${path}`, { method: "POST", headers: t ? { Authorization: `Bearer ${t.accessToken}`, "Accept-Language": getCurrentLanguage() } : { "Accept-Language": getCurrentLanguage() }, body: form });
  };
  let res = await doFetch();
  if (res.status === 401 && getTokens(scope) && (await refresh(scope))) res = await doFetch();
  if (!res.ok) throw new ApiError(res.status, await readError(res));
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/** Downloads a file from an authenticated endpoint (a plain link cannot send the bearer token). */
export async function download(scope: Scope, path: string, fallbackName: string) {
  const doFetch = () => {
    const t = getTokens(scope);
    return fetch(`${API_URL}${path}`, { headers: t ? { Authorization: `Bearer ${t.accessToken}`, "Accept-Language": getCurrentLanguage() } : { "Accept-Language": getCurrentLanguage() } });
  };
  let res = await doFetch();
  if (res.status === 401 && getTokens(scope) && (await refresh(scope))) res = await doFetch();
  if (!res.ok) throw new ApiError(res.status, await readError(res));
  const m = /filename="?([^";]+)"?/i.exec(res.headers.get("Content-Disposition") ?? "");
  const url = URL.createObjectURL(await res.blob());
  const a = document.createElement("a");
  a.href = url;
  a.download = m?.[1] ?? fallbackName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
}

export const qs = (params: Record<string, string | number | boolean | null | undefined>) => {
  const s = Object.entries(params)
    .filter(([, v]) => v !== undefined && v !== null && v !== "")
    .map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(String(v))}`)
    .join("&");
  return s ? `?${s}` : "";
};

/** Public endpoints (storefront catalogue, customer sign-in, staff sign-in): never send or refresh a token. */
export const pub = <T,>(path: string) => api<T>("staff", path, { auth: false });
export const pubPost = <T,>(path: string, body: unknown) => api<T>("staff", path, { method: "POST", body, auth: false });
