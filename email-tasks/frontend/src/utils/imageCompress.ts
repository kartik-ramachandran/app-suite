// Downscale images client-side to a compact JPEG data-URI before upload.

/** Downscale an image data-URI so its longer side is at most `maxDim` pixels. */
export function compressDataUrl(dataUrl: string, maxDim = 1400, quality = 0.85): Promise<string> {
  return new Promise((resolve, reject) => {
    const img = new Image()
    img.onload = () => {
      const scale = Math.min(1, maxDim / Math.max(img.width, img.height))
      const canvas = document.createElement('canvas')
      canvas.width = Math.round(img.width * scale)
      canvas.height = Math.round(img.height * scale)
      const ctx = canvas.getContext('2d')
      if (!ctx) return reject(new Error('canvas'))
      ctx.drawImage(img, 0, 0, canvas.width, canvas.height)
      resolve(canvas.toDataURL('image/jpeg', quality))
    }
    img.onerror = () => reject(new Error('image'))
    img.src = dataUrl
  })
}

/** Read a picked image file and downscale it (see compressDataUrl). */
export function compressImage(file: File, maxDim = 1400, quality = 0.85): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => compressDataUrl(reader.result as string, maxDim, quality).then(resolve, reject)
    reader.onerror = () => reject(new Error('read'))
    reader.readAsDataURL(file)
  })
}
