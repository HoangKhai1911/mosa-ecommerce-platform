/**
 * Example product catalog a business can edit and upload (registration form or Data page).
 * "category" must be the name or slug of one of the platform's fixed categories; a product without a valid one is saved
 * but not listed on the marketplace.
 */
export const CATALOG_SAMPLE = {
  products: [
    {
      name: "Cotton T-shirt",
      description: "Soft 100% cotton, regular fit.",
      status: "Active",
      category: "Áo nam",
      variants: [
        { sku: "TSHIRT-M", name: "Size M", priceVnd: 199000, compareAtPriceVnd: 249000, weightGrams: 200, stock: 50 },
        { sku: "TSHIRT-L", name: "Size L", priceVnd: 199000, weightGrams: 210, stock: 30 },
      ],
    },
    {
      name: "Canvas tote bag",
      category: "Túi xách & ví",
      variants: [{ sku: "TOTE-1", name: "Default", priceVnd: 89000, stock: 100 }],
    },
  ],
};

/** Checks the shape before anything is sent, so obvious mistakes show up immediately. The server validates everything again. */
export function checkCatalog(text: string): string | null {
  let data: unknown;
  try { data = JSON.parse(text); } catch { return "This file is not valid JSON."; }
  const list = Array.isArray(data) ? data : (data as { products?: unknown })?.products;
  if (!Array.isArray(list) || list.length === 0) return 'The file needs a "products" list with at least one product.';
  for (const [i, p] of list.entries()) {
    const prod = p as { name?: unknown; variants?: unknown };
    if (typeof prod?.name !== "string" || !prod.name.trim()) return `Product ${i + 1} has no "name".`;
    if (!Array.isArray(prod.variants) || prod.variants.length === 0) return `Product "${prod.name}" needs at least one variant.`;
  }
  return null;
}

export function downloadCatalogSample() {
  const url = URL.createObjectURL(new Blob([JSON.stringify(CATALOG_SAMPLE, null, 2)], { type: "application/json" }));
  const a = document.createElement("a");
  a.href = url; a.download = "catalog-sample.json"; document.body.appendChild(a); a.click(); a.remove(); URL.revokeObjectURL(url);
}
