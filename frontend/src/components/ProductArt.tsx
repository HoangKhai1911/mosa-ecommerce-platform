import type { CSSProperties, ReactNode } from "react";
import { imageUrl, initial, tint } from "@/lib/format";

/** The picture area of a product tile: the first photo if the store uploaded one, otherwise the product's initial on a soft colour. */
export function ProductArt({ store, name, imageId, children, style }: { store: string; name: string; imageId?: string | null; children?: ReactNode; style?: CSSProperties }) {
  return (
    <div className={`tile-art${imageId ? " has-photo" : ""}`} style={{ ...tint(name), ...style }} aria-hidden={imageId ? undefined : true}>
      {imageId ? (
        // eslint-disable-next-line @next/next/no-img-element
        <img src={imageUrl(store, imageId)} alt={name} loading="lazy" />
      ) : initial(name)}
      {children}
    </div>
  );
}
