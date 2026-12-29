/** Ollama treats "llama3.2" and "llama3.2:latest" as the same model. */
export function sameModel(a: string, b: string): boolean {
  const norm = (s: string) => (s.includes(':') ? s : `${s}:latest`)
  return norm(a.trim()) === norm(b.trim())
}
