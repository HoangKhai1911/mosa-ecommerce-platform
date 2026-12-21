"use client";
import { useLanguage } from "@/lib/i18n";
import { get, post } from "@/lib/api";
import { useLoad } from "@/lib/hooks";
import type { CategoryDto, PlatformCategoryDto } from "@/lib/types";

/** The platform's fixed category list (same for every store), loaded once per page. */
export function usePlatformCategories() {
  return useLoad(() => get<PlatformCategoryDto[]>("staff", "/catalog/platform-categories"), []);
}

/**
 * Returns the id of the store's own copy of a platform category, creating it the first time it is used.
 * A store cannot invent categories: the server only accepts names from the platform list.
 */
export async function categoryIdFor(slug: string, mine: CategoryDto[], platform: PlatformCategoryDto[]): Promise<{ id: string; created: CategoryDto | null }> {
  const have = mine.find((c) => c.slug === slug);
  if (have) return { id: have.id, created: null };
  const name = platform.find((c) => c.slug === slug)?.name ?? slug;
  try {
    const created = await post<CategoryDto>("staff", "/catalog/categories", { name });
    return { id: created.id, created };
  } catch (e) {
    // The list on screen may be out of date (the category was created a moment ago): look again before giving up.
    const fresh = (await get<CategoryDto[]>("staff", "/catalog/categories")).find((c) => c.slug === slug);
    if (fresh) return { id: fresh.id, created: null };
    throw e;
  }
}

/** Drop-down of the platform categories, grouped. The value is the category slug; "" means none. */
export function CategorySelect({ value, onChange, categories, disabled }: {
  value: string; onChange: (slug: string) => void; categories: PlatformCategoryDto[]; disabled?: boolean;
}) {
  const { t } = useLanguage();
  const groups = Array.from(new Set(categories.map((c) => c.group)));
  return (
    <select value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)}>
      <option value="">{t("None (not listed on the marketplace)")}</option>
      {groups.map((g) => (
        <optgroup key={g} label={g}>
          {categories.filter((c) => c.group === g).map((c) => <option key={c.slug} value={c.slug}>{c.name}</option>)}
        </optgroup>
      ))}
    </select>
  );
}
