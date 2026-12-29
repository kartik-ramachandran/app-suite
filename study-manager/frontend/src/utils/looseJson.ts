// Helpers for model-generated JSON, which is untrusted: any element may be
// null, a number, an array or an object. Coerce at the boundary so a single
// malformed item can't white-screen a renderer.

export type Loose = Record<string, unknown>

/** Any value as display text (objects are JSON-stringified). */
export const toText = (v: unknown): string =>
  typeof v === 'string' ? v : v == null ? '' : typeof v === 'object' ? JSON.stringify(v) : String(v)

/** The non-null elements of an array, or [] for anything else. */
export const toArray = (v: unknown): unknown[] => (Array.isArray(v) ? v.filter(x => x != null) : [])

/** A plain object view of a value ({} for primitives and arrays). */
export const toRecord = (v: unknown): Loose =>
  v !== null && typeof v === 'object' && !Array.isArray(v) ? (v as Loose) : {}

/** The elements of an array as plain-object views. */
export const toRecords = (v: unknown): Loose[] => toArray(v).map(toRecord)
