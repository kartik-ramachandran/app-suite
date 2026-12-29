import PhosphorIcon from '../../components/PhosphorIcon'

/** Paste a public Google Drive or OneDrive link to use as context. */
export default function CloudPanel({ url, onUrlChange, onClose }: {
  url: string
  onUrlChange: (url: string) => void
  onClose: () => void
}) {
  return (
    <div className="ac-cloud-panel">
      <div className="ac-cloud-panel-header">
        <PhosphorIcon className="bi bi-cloud-fill" /> Import document from cloud storage
        <button className="ac-cloud-close" onClick={onClose} title="Close">
          <PhosphorIcon className="bi bi-x-lg" />
        </button>
      </div>
      <p className="ac-cloud-panel-sub">
        Paste a public share link from Google Drive or OneDrive. The document will be read and used as context — never stored.
      </p>
      <div className="ac-cloud-providers">
        <div className="ac-cloud-provider">
          <svg width="18" height="18" viewBox="0 0 48 48" fill="none" xmlns="http://www.w3.org/2000/svg">
            <path d="M15.1 35.3l-9.5-16.5 9-15.6L24 19.2z" fill="#0066DA"/>
            <path d="M32.9 35.3H15.1L24 19.2l8.9-3.3z" fill="#00AC47"/>
            <path d="M42.4 18.8l-9.5 16.5H15.1l8.9-15.6z" fill="#EA4335"/>
            <path d="M24 3.2l9.4 15.9-8.5 0.1L15.6 3.2z" fill="#00832D"/>
            <path d="M33.4 19.1l9 16.2H15.1L24 19.2z" fill="#2684FC"/>
            <path d="M15.6 3.2l8.4 16-9 0.1L6.1 3.2z" fill="#FFBA00"/>
          </svg>
          Google Drive
        </div>
        <div className="ac-cloud-provider">
          <svg width="18" height="18" viewBox="0 0 24 24" fill="none" xmlns="http://www.w3.org/2000/svg">
            <path d="M5.5 12.5L2 17h20l-3.5-4.5L14 18l-4-3z" fill="#0364B8"/>
            <path d="M8.5 6L4 13.5h8l-2-5z" fill="#0078D4"/>
            <path d="M8.5 6l6 0.5 3 7H12z" fill="#1490DF"/>
            <path d="M14.5 6.5l5 7H12z" fill="#28A8E8"/>
          </svg>
          OneDrive
        </div>
      </div>
      <div className="ac-cloud-input-row">
        <input
          className="ac-cloud-input"
          type="url"
          placeholder="https://drive.google.com/file/d/... or https://1drv.ms/..."
          value={url}
          onChange={e => onUrlChange(e.target.value)}
        />
        <button className="ac-cloud-use-btn" onClick={onClose} disabled={!url.trim()}>
          Use link
        </button>
      </div>
      {url && (
        <div className="ac-cloud-selected">
          <PhosphorIcon className="bi bi-check-circle-fill" /> Link ready — send a message to analyse the document
        </div>
      )}
    </div>
  )
}
