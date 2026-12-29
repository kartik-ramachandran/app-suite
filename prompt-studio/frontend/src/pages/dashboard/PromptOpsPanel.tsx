import type { PromptAuditEvent, PromptVersion, TopPromptPerformer } from './types'

interface PromptOpsPanelProps {
  isMobile: boolean
  /** Ops actions and history only show while a prompt is being edited. */
  editing: boolean
  requestApprovalDisabled: boolean
  onRequestApproval: () => void
  onApprove: () => void
  versions: PromptVersion[]
  audit: PromptAuditEvent[]
  topPerformers: TopPromptPerformer[]
}

/** "Prompt Ops" (approvals, versions, audit trail) and "Top Performers" cards. */
export default function PromptOpsPanel({
  isMobile, editing, requestApprovalDisabled, onRequestApproval, onApprove, versions, audit, topPerformers,
}: PromptOpsPanelProps) {
  return (
    <div className={`gpd-ops-grid${isMobile ? ' is-mobile' : ''}`}>
      <div className="gpd-card gpd-card-ops">
        <div className="gpd-ops-head">
          <div>
            <div className="gpd-card-title">Prompt Ops</div>
            <div className="gpd-card-sub">Approvals, versions, and audit activity for the prompt being edited.</div>
          </div>
          {editing && (
            <div className="gpd-ops-actions">
              <button
                type="button"
                onClick={onRequestApproval}
                disabled={requestApprovalDisabled}
                className={`gpd-ops-request${requestApprovalDisabled ? ' is-disabled' : ''}`}
              >
                Request Approval
              </button>
              <button type="button" onClick={onApprove} className="gpd-ops-approve">Approve</button>
            </div>
          )}
        </div>
        {editing && (
          <div className={`gpd-ops-history${isMobile ? ' is-mobile' : ''}`}>
            <div>
              <div className="gpd-ops-label">Versions</div>
              <div className="gpd-ops-list">
                {versions.length === 0 && <div className="gpd-ops-empty">No versions yet.</div>}
                {versions.map(version => (
                  <div key={`${version.versionNumber}-${version.createdAt}`} className="gpd-ops-item">
                    <div className="gpd-ops-item-head">
                      <strong>v{version.versionNumber}</strong>
                      <span className="gpd-ops-time">{new Date(version.createdAt).toLocaleDateString()}</span>
                    </div>
                    <div className="gpd-ops-detail">{version.status || 'draft'}{version.changeNote ? ` · ${version.changeNote}` : ''}</div>
                  </div>
                ))}
              </div>
            </div>
            <div>
              <div className="gpd-ops-label">Audit Trail</div>
              <div className="gpd-ops-list">
                {audit.length === 0 && <div className="gpd-ops-empty">No audit events yet.</div>}
                {audit.map((event, index) => (
                  <div key={`${event.eventType}-${event.createdAt}-${index}`} className="gpd-ops-item">
                    <div className="gpd-ops-item-head">
                      <strong className="gpd-capitalize">{event.eventType.replace(/_/g, ' ')}</strong>
                      <span className="gpd-ops-time">{new Date(event.createdAt).toLocaleString()}</span>
                    </div>
                    <div className="gpd-ops-detail">{event.detailsJson || 'No extra metadata recorded.'}</div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        )}
      </div>

      <div className="gpd-card gpd-card-ops">
        <div className="gpd-card-title gpd-mb-6">Top Performers</div>
        <div className="gpd-card-sub gpd-mb-10">Prompt analytics snapshot from recent runs.</div>
        <div className="gpd-stack-8">
          {topPerformers.length === 0 && <div className="gpd-ops-empty">No analytics available yet.</div>}
          {topPerformers.slice(0, 5).map(prompt => (
            <div key={prompt.id} className="gpd-ops-item">
              <div className="gpd-ops-item-head gpd-mb-0">
                <strong>{prompt.name}</strong>
                <span className="gpd-ops-time">{prompt.executionCount ?? 0} runs</span>
              </div>
              <div className="gpd-ops-detail">{prompt.category || 'General'}{typeof prompt.averageScore === 'number' ? ` · score ${prompt.averageScore.toFixed(2)}` : ''}</div>
            </div>
          ))}
        </div>
      </div>
    </div>
  )
}
