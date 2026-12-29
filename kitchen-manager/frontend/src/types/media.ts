/** How list endpoints describe a stored photo. */
export interface StoredImage {
  /** Inline data URI. Sent when an item is created; null in lists. */
  imageData?: string | null
  /** Signed, relative link ("/api/…/image?…") from lists. Expires after about two hours. */
  imageUrl?: string | null
}
