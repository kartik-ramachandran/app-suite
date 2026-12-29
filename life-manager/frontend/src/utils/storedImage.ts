import { apiOrigin } from '../services/api'
import type { StoredImage } from '../types/media'

/** The `src` for a stored photo, or undefined when the item has none. */
export function storedImageSrc(item: StoredImage): string | undefined {
  return item.imageData ?? (item.imageUrl ? apiOrigin + item.imageUrl : undefined)
}
