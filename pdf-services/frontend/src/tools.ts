// Every tool on the page: what it's called, what it takes, and which route of
// the PDF service (backend/PdfAI.API) does the work. Written for people who
// aren't developers — names say what you get, not how it's done.

export type Field =
  | { kind: 'text'; name: string; label: string; placeholder?: string; required?: boolean; help?: string; password?: boolean }
  | { kind: 'number'; name: string; label: string; value: number; min?: number; max?: number; step?: number; help?: string }
  | { kind: 'select'; name: string; label: string; value: string; options: Array<[value: string, label: string]>; help?: string }
  | { kind: 'check'; name: string; label: string; value?: boolean; help?: string }
  | { kind: 'lines'; name: string; label: string; placeholder?: string; required?: boolean; help?: string }

export interface Tool {
  id: string
  group: GroupId
  title: string
  blurb: string
  icon: string
  route: string
  /** What files it takes. `many` sends them all as `files`; otherwise one `file`. */
  accept: string
  many?: boolean
  /** Button text. */
  action: string
  fields?: Field[]
  /** Needs a program installed on this computer (checked when it fails). */
  needs?: 'ocr' | 'office'
  /** Form filling: lists the form's fields first, then fills them. */
  form?: boolean
}

export type GroupId = 'read' | 'to-pdf' | 'from-pdf' | 'pages' | 'protect'

export const GROUPS: Array<{ id: GroupId; title: string; caption: string }> = [
  { id: 'read', title: 'Read scans (OCR)', caption: 'Turn scanned pages and photos into text you can search and copy' },
  { id: 'to-pdf', title: 'Make a PDF', caption: 'From Word, Excel, PowerPoint, web pages, text or pictures' },
  { id: 'from-pdf', title: 'Convert a PDF', caption: 'Into Word, Excel, PowerPoint, pictures or plain text' },
  { id: 'pages', title: 'Pages', caption: 'Merge, split, rotate, reorder and shrink' },
  { id: 'protect', title: 'Mark & protect', caption: 'Watermarks, page numbers, passwords, redaction and forms' },
]

const PAGES_HELP = 'Page numbers and ranges, like 1-3, 5. Leave empty for every page.'
// Only languages whose data Tesseract has on this computer; its installer adds
// English by default. More can be added by re-running the Tesseract installer.
const OCR_LANGUAGES: Array<[string, string]> = [['eng', 'English']]
const OCR_FIELDS: Field[] = [
  { kind: 'select', name: 'languages', label: 'Language of the text', value: 'eng', options: OCR_LANGUAGES, help: 'More languages can be added with the Tesseract installer.' },
]

export const TOOLS: Tool[] = [
  // ── Read scans ──
  { id: 'searchable', group: 'read', title: 'Make a scan searchable', blurb: 'Adds hidden, selectable text to scanned pages. The PDF looks the same but you can search and copy.',
    icon: 'magnifying-glass', route: 'searchable', accept: '.pdf', action: 'Make searchable', fields: OCR_FIELDS, needs: 'ocr' },
  { id: 'ocr', group: 'read', title: 'Get the text from a scan', blurb: 'Reads every page of a scanned PDF and gives you the words as a text file.',
    icon: 'scan', route: 'ocr', accept: '.pdf', action: 'Read the text', fields: OCR_FIELDS, needs: 'ocr' },
  { id: 'extract-images', group: 'read', title: 'Save the pictures', blurb: 'Pulls every picture out of a PDF into a zip file.',
    icon: 'images', route: 'extract-images', accept: '.pdf', action: 'Save pictures' },

  // ── Make a PDF ──
  { id: 'any-to-pdf', group: 'to-pdf', title: 'Anything to PDF', blurb: 'Word, Excel, PowerPoint, a web page, Markdown, text or a picture — as a PDF.',
    icon: 'file-arrow-up', route: 'any-to-pdf', accept: '.doc,.docx,.xls,.xlsx,.ppt,.pptx,.html,.htm,.md,.txt,.png,.jpg,.jpeg,.gif,.bmp,.tif,.tiff,.webp', action: 'Make PDF', needs: 'office' },
  { id: 'images-to-pdf', group: 'to-pdf', title: 'Pictures to one PDF', blurb: 'Puts photos or scans into a single PDF, one per page, in the order you add them.',
    icon: 'image-square', route: 'images-to-pdf', accept: '.png,.jpg,.jpeg,.gif,.bmp,.tif,.tiff,.webp', many: true, action: 'Make PDF' },

  // ── Convert a PDF ──
  { id: 'pdf-to-word', group: 'from-pdf', title: 'PDF to Word', blurb: 'An editable Word document with real paragraphs and tables.',
    icon: 'file-doc', route: 'pdf-to-word', accept: '.pdf', action: 'Convert to Word' },
  { id: 'pdf-to-excel', group: 'from-pdf', title: 'PDF to Excel', blurb: 'Tables from the PDF as an Excel workbook.',
    icon: 'file-xls', route: 'pdf-to-excel', accept: '.pdf', action: 'Convert to Excel' },
  { id: 'pdf-to-powerpoint', group: 'from-pdf', title: 'PDF to PowerPoint', blurb: 'One slide per page.',
    icon: 'file-ppt', route: 'pdf-to-powerpoint', accept: '.pdf', action: 'Convert to PowerPoint' },
  { id: 'pdf-to-images', group: 'from-pdf', title: 'PDF to pictures', blurb: 'Every page as a picture, in a zip file.',
    icon: 'file-image', route: 'pdf-to-images', accept: '.pdf', action: 'Convert to pictures',
    fields: [
      { kind: 'select', name: 'format', label: 'Picture type', value: 'jpg', options: [['jpg', 'JPG (smaller)'], ['png', 'PNG (sharper)']] },
      { kind: 'select', name: 'dpi', label: 'Quality', value: '150', options: [['96', 'Screen'], ['150', 'Good'], ['300', 'Print']] },
    ] },
  { id: 'pdf-to-text', group: 'from-pdf', title: 'PDF to text', blurb: 'Just the words, as a plain text file.',
    icon: 'file-text', route: 'pdf-to-text', accept: '.pdf', action: 'Get the text' },
  { id: 'pdf-to-markdown', group: 'from-pdf', title: 'PDF to Markdown', blurb: 'Text with headings and lists kept, for notes and wikis.',
    icon: 'markdown-logo', route: 'pdf-to-markdown', accept: '.pdf', action: 'Convert to Markdown' },

  // ── Pages ──
  { id: 'merge', group: 'pages', title: 'Merge PDFs', blurb: 'Joins several PDFs into one, in the order you add them.',
    icon: 'stack', route: 'merge', accept: '.pdf', many: true, action: 'Merge' },
  { id: 'split', group: 'pages', title: 'Split a PDF', blurb: 'Breaks a PDF into separate files, by page ranges or every few pages.',
    icon: 'scissors', route: 'split/ranges', accept: '.pdf', action: 'Split',
    fields: [
      { kind: 'text', name: 'ranges', label: 'Ranges', placeholder: '1-3, 4-6, 7', help: 'Each range becomes its own file. Or use “Every … pages” instead.' },
      { kind: 'number', name: 'everyPages', label: 'Or every … pages', value: 0, min: 0, max: 500, help: '0 means use the ranges above.' },
    ] },
  { id: 'remove-pages', group: 'pages', title: 'Remove pages', blurb: 'Takes out the pages you name.',
    icon: 'trash', route: 'remove-pages', accept: '.pdf', action: 'Remove pages',
    fields: [{ kind: 'text', name: 'pages', label: 'Pages to remove', placeholder: '2, 5-7', required: true }] },
  { id: 'organize', group: 'pages', title: 'Reorder pages', blurb: 'Puts the pages in a new order, or keeps only some.',
    icon: 'arrows-down-up', route: 'organize', accept: '.pdf', action: 'Reorder',
    fields: [{ kind: 'text', name: 'pages', label: 'New order', placeholder: '3, 1, 2, 4-10', required: true, help: 'Pages you leave out are dropped.' }] },
  { id: 'rotate', group: 'pages', title: 'Rotate pages', blurb: 'Turns pages a quarter, half or three-quarter turn.',
    icon: 'arrow-clockwise', route: 'rotate', accept: '.pdf', action: 'Rotate',
    fields: [
      { kind: 'select', name: 'degrees', label: 'Turn', value: '90', options: [['90', 'Right (90°)'], ['180', 'Upside down (180°)'], ['270', 'Left (270°)']] },
      { kind: 'text', name: 'pages', label: 'Which pages', placeholder: 'All pages', help: PAGES_HELP },
    ] },
  { id: 'compress', group: 'pages', title: 'Make it smaller', blurb: 'Shrinks a PDF so it’s easier to email.',
    icon: 'arrows-in', route: 'compress', accept: '.pdf', action: 'Shrink',
    fields: [{ kind: 'select', name: 'quality', label: 'How small', value: 'recommended', options: [['less', 'A little (best quality)'], ['recommended', 'Balanced'], ['extreme', 'As small as possible']] }] },
  { id: 'repair', group: 'pages', title: 'Repair a PDF', blurb: 'Fixes a PDF that won’t open or shows errors.',
    icon: 'first-aid-kit', route: 'repair', accept: '.pdf', action: 'Repair' },

  // ── Mark & protect ──
  { id: 'watermark', group: 'protect', title: 'Add a watermark', blurb: 'Writes a word like CONFIDENTIAL across every page.',
    icon: 'drop', route: 'watermark', accept: '.pdf', action: 'Add watermark',
    fields: [
      { kind: 'text', name: 'text', label: 'Watermark text', placeholder: 'CONFIDENTIAL', required: true },
      { kind: 'select', name: 'opacity', label: 'Strength', value: '0.31', options: [['0.15', 'Faint'], ['0.31', 'Normal'], ['0.6', 'Strong']] },
    ] },
  { id: 'page-numbers', group: 'protect', title: 'Number the pages', blurb: 'Adds page numbers to every page.',
    icon: 'list-numbers', route: 'page-numbers', accept: '.pdf', action: 'Add numbers',
    fields: [
      { kind: 'select', name: 'position', label: 'Where', value: 'bottom-center', options: [['bottom-center', 'Bottom, centre'], ['bottom-right', 'Bottom, right'], ['bottom-left', 'Bottom, left'], ['top-center', 'Top, centre'], ['top-right', 'Top, right'], ['top-left', 'Top, left']] },
      { kind: 'number', name: 'startAt', label: 'Start at', value: 1, min: 1, max: 9999 },
    ] },
  { id: 'redact', group: 'protect', title: 'Black out words', blurb: 'Permanently removes names, numbers or any words you list — not just covered up.',
    icon: 'eye-slash', route: 'redact', accept: '.pdf', action: 'Black out',
    fields: [
      { kind: 'lines', name: 'terms', label: 'Words to remove (one per line)', placeholder: 'Jane Smith\nAccount 1234', required: true },
      { kind: 'check', name: 'matchCase', label: 'Only exact capitals' },
    ] },
  { id: 'protect', group: 'protect', title: 'Add a password', blurb: 'Nobody can open the PDF without the password.',
    icon: 'lock-key', route: 'protect', accept: '.pdf', action: 'Protect',
    fields: [
      { kind: 'text', name: 'userPassword', label: 'Password to open it', required: true, password: true },
      { kind: 'text', name: 'ownerPassword', label: 'Password to change it', required: true, password: true, help: 'Needed to edit or print. Can be the same.' },
    ] },
  { id: 'unlock', group: 'protect', title: 'Remove a password', blurb: 'Saves a copy that opens without a password (you need to know it).',
    icon: 'lock-key-open', route: 'unlock', accept: '.pdf', action: 'Remove password',
    fields: [{ kind: 'text', name: 'password', label: 'Current password', password: true }] },
  { id: 'fill', group: 'protect', title: 'Fill in a form', blurb: 'Types into a PDF form’s boxes for you, and can lock the answers in.',
    icon: 'textbox', route: 'forms/fill', accept: '.pdf', action: 'Fill in', form: true,
    fields: [{ kind: 'check', name: 'flatten', label: 'Lock the answers in (no more editing)' }] },
  { id: 'metadata', group: 'protect', title: 'Edit the details', blurb: 'Changes the title and author people see, or wipes them.',
    icon: 'identification-card', route: 'metadata/update', accept: '.pdf', action: 'Save details',
    fields: [
      { kind: 'text', name: 'title', label: 'Title' },
      { kind: 'text', name: 'author', label: 'Author' },
      { kind: 'text', name: 'subject', label: 'Subject' },
      { kind: 'check', name: 'clear', label: 'Remove all hidden details instead' },
    ] },
]
