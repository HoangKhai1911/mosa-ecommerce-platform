"use client";
import { useLanguage } from "@/lib/i18n";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useEffect, useRef, useState } from "react";
import { pub, pubPost, get, post, setTokens } from "@/lib/api";
import { setPortal } from "@/lib/portal";
import type { LoginResult } from "@/lib/types";
import { Alert, ErrorText, Field, Loading } from "@/components/ui";
import { checkCatalog, downloadCatalogSample } from "@/lib/catalogSample";
import type { ImportResult, PlatformCategoryDto } from "@/lib/types";

function RegisterForm() {
  const { t } = useLanguage();
  const router = useRouter();
  const token = useSearchParams().get("token") ?? "";
  const [email, setEmail] = useState<string | null>(null);
  const [linkError, setLinkError] = useState<string | null>(null);
  const [f, setF] = useState({ password: "", phone: "", businessType: "enterprise", legalName: "", brandName: "", taxCode: "", slug: "" });
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const checked = useRef(false);
  const [catalog, setCatalog] = useState("");
  const [catalogName, setCatalogName] = useState("");
  const [report, setReport] = useState<ImportResult | null>(null);
  const [platformCats, setPlatformCats] = useState<PlatformCategoryDto[]>([]);
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setF({ ...f, [k]: e.target.value });

  useEffect(() => {
    if (checked.current) return;
    checked.current = true;
    if (!token) { setLinkError("This page needs the link we emailed you."); return; }
    pubPost<{ email: string }>("/business/invite/check", { token })
      .then((r) => setEmail(r.email))
      .catch((e) => setLinkError(e instanceof Error ? e.message : "This link is invalid or has expired"));
  }, [token]);

  useEffect(() => {
    pub<PlatformCategoryDto[]>("/market/platform-categories").then(setPlatformCats).catch(() => { /* the list is only a hint */ });
  }, []);

  function pickCatalog(file: File | undefined) {
    setCatalog(""); setCatalogName(""); setError(null);
    if (!file) return;
    if (file.size > 1_500_000) { setError("The product file is larger than 1.5 MB."); return; }
    void file.text().then((t) => {
      const bad = checkCatalog(t);
      if (bad) { setError(bad); return; }
      setCatalog(t); setCatalogName(file.name);
    });
  }

  async function submit() {
    if (!email) return;
    if (!catalog) { setError("Choose your product file (JSON) before registering."); return; }
    setBusy(true);
    setError(null);
    try {
      await pubPost("/business/register", {
        token, password: f.password, businessType: f.businessType, legalName: f.legalName, taxCode: f.taxCode, slug: f.slug,
        ...(f.phone ? { phone: f.phone } : {}), ...(f.brandName ? { brandName: f.brandName } : {}),
      });
      const r = await pubPost<LoginResult>("/auth/login", { email, password: f.password, portal: "business" });
      if (r.accessToken && r.refreshToken) {
        setPortal("business");
        setTokens("staff", { accessToken: r.accessToken, refreshToken: r.refreshToken });
        await get("staff", "/me");
        // The store is open; now load the product catalog. A problem here does not undo the registration.
        let res: ImportResult | null = null;
        try { res = await post<ImportResult>("staff", "/data/import/catalog-json", { json: catalog }); }
        catch (e) { res = { applied: false, productsCreated: 0, variantsCreated: 0, variantsUpdated: 0, errors: [{ row: 1, message: e instanceof Error ? e.message : "Import failed" }] }; }
        // Products with no valid platform category are saved but not listed: show them before moving on.
        if (res.applied && !(res.warnings?.length)) router.replace("/dashboard/verification");
        else setReport(res);
      } else router.replace("/business/login");
    } catch (e) {
      setError(e instanceof Error ? e.message : "Registration failed");
    } finally {
      setBusy(false);
    }
  }

  if (linkError) {
    return (
      <div className="narrow"><div className="card stack">
        <h1>{t("Link not valid")}</h1>
        <Alert kind="bad">{linkError}</Alert>
        <p className="small"><Link href="/business">{t("Get a new link")}</Link></p>
      </div></div>
    );
  }
  if (!email) return <Loading loading />;

  if (report) {
    return (
      <div className="narrow" style={{ maxWidth: 640 }}><div className="card stack">
        <h1>{t("Your store is open")}</h1>
        {report.applied ? (
          <>
            <Alert kind="ok">{report.productsCreated} {t("new product(s),")}{" "}{report.variantsCreated} {t("new variant(s),")}{" "}{t("were saved.")}</Alert>
            <Alert kind="warn">
              <strong>{t("These products are not listed on the marketplace yet because they have no valid platform category:")}</strong>
              <ul>{(report.warnings ?? []).map((w, i) => <li key={i}>{t(w.message)}</li>)}</ul>
              <span>{t("Open each product and choose a category, or fix the file and import it again under Data.")}</span>
            </Alert>
            <div className="row">
              <button onClick={() => router.replace("/dashboard/products")}>{t("Go to Products")}</button>
              <button className="secondary" onClick={() => router.replace("/dashboard/verification")}>{t("Continue")}</button>
            </div>
          </>
        ) : (
          <>
            <Alert kind="warn">
              <strong>{t("Your products were not loaded. Fix the file and upload it again under Data in your dashboard:")}</strong>
              <ul>{report.errors.map((e, i) => <li key={i}>{t("Item")}{" "}{Math.max(1, e.row - 1)}{t(":")}{" "}{e.message}</li>)}</ul>
            </Alert>
            <div className="row">
              <button onClick={() => router.replace("/dashboard/data")}>{t("Go to Data")}</button>
              <button className="secondary" onClick={() => router.replace("/dashboard/verification")}>{t("Skip for now")}</button>
            </div>
          </>
        )}
      </div></div>
    );
  }

  return (
    <div className="narrow" style={{ maxWidth: 640 }}>
      <div className="card stack">
        <div className="auth-brand-row"><Link href="/" className="auth-brand-link"><BrandLogo size="sm" /></Link><LanguageToggle /></div>
        <h1>{t("Register your business")}</h1>
        <Alert kind="ok">{t("Your email")}{" "}{email} {t("is confirmed. Your store opens as soon as you submit this form.")}</Alert>
        <ErrorText error={error} />
        <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
          <div className="form-grid">
            <Field name={t("Owner email")}><input value={email} readOnly /></Field>
            <Field name={t("Password (12+ characters)")}><input type="password" minLength={12} required autoComplete="new-password" value={f.password} onChange={set("password")} /></Field>
            <Field name={t("Phone (optional)")}><input value={f.phone} onChange={set("phone")} placeholder={t("0901234567")} /></Field>
            <Field name={t("Business type")}>
              <select value={f.businessType} onChange={set("businessType")}>
                <option value="enterprise">{t("Enterprise")}</option>
                <option value="household">{t("Household business")}</option>
                <option value="individual">{t("Individual")}</option>
              </select>
            </Field>
            <Field name={t("Legal name")}><input required value={f.legalName} onChange={set("legalName")} /></Field>
            <Field name={t("Brand name (optional)")}><input value={f.brandName} onChange={set("brandName")} /></Field>
            <Field name={t("Tax code (10 digits)")}><input required value={f.taxCode} onChange={set("taxCode")} placeholder={t("0312345678")} /></Field>
            <Field name={t("Store address (slug)")}><input required value={f.slug} onChange={(e) => setF({ ...f, slug: e.target.value.toLowerCase() })} placeholder={t("my-shop")} /></Field>
            <Field name={t("Product file (JSON)")}>
              <input type="file" required accept=".json,application/json" onChange={(e) => pickCatalog(e.target.files?.[0])} />
            </Field>
          </div>
          <p className="small muted">
            {t("List the products you want to sell, with their variants, prices and stock.")}{" "}
            <button type="button" className="link" onClick={downloadCatalogSample}>{t("Download a sample file")}</button>{t(".")}{" "}{catalogName && <> {t("Selected:")}{" "}{catalogName}{t(".")}</>} {t("They go on sale as soon as your store opens.")}{" "}</p>
          <p className="small muted">
            {t("Give each product a \"category\" from the platform list. A product without a valid category is saved but not shown on the marketplace.")}
          </p>
          {platformCats.length > 0 && (
            <details className="small">
              <summary>{t("Platform categories you can use")}</summary>
              <ul>
                {Array.from(new Set(platformCats.map((c) => c.group))).map((g) => (
                  <li key={g}><strong>{g}:</strong>{" "}{platformCats.filter((c) => c.group === g).map((c) => c.name).join(", ")}</li>
                ))}
              </ul>
            </details>
          )}
          <button className="accent" disabled={busy}>{busy ? t("Opening your store…") : t("Open my store")}</button>
        </form>
        <p className="small">{t("You can upload your business documents right after registering. Already registered?")}{" "}<Link href="/business/login">{t("Sign in")}</Link>{t(".")}</p>
      </div>
    </div>
  );
}

export default function RegisterStorePage() {
  const { t } = useLanguage();
  return <Suspense fallback={<Loading loading />}><RegisterForm /></Suspense>;
}
