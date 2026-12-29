import PhosphorIcon from '../components/PhosphorIcon'
import { urgencyOf, whenLabel } from '../home/homeUtils'
import { vehicleName, type Vehicle } from './types'

interface Props { vehicles: Vehicle[]; onOpen: (id: number) => void }

/** Each vehicle with its soonest due item highlighted. */
export default function VehicleCards({ vehicles, onOpen }: Props) {
  return (
    <ul className="hx-grid hx-list" style={{ display: 'grid' }}>
      {vehicles.map(v => {
        const next = v.dueItems[0]
        const u = next ? urgencyOf(next.daysAway) : 'ok'
        return (
          <li key={v.id}>
            <button type="button" className="hx-card-btn" onClick={() => onOpen(v.id)} aria-label={`Open ${vehicleName(v)}`}>
              <div className="hx-card-body">
                <strong>{vehicleName(v)}</strong>
                <span className="hx-muted">
                  {[v.plate, v.latestOdometer != null ? `${v.latestOdometer.toLocaleString()} ${v.distanceUnit}` : null].filter(Boolean).join(' · ') || 'No plate or odometer yet'}
                </span>
                {next ? (
                  <span className="hx-due">
                    <span className={`hx-badge ${u}`}>{u === 'overdue' ? 'Overdue' : u === 'soon' ? 'Due soon' : 'Next'}</span>
                    {next.label} {whenLabel(next.daysAway)} <span className="hx-muted">({next.date})</span>
                  </span>
                ) : <span className="hx-muted"><PhosphorIcon className="bi bi-info-circle" /> Add dates or a service to see what's next.</span>}
                {v.dueItems.length > 1 && (
                  <span className="hx-muted hx-small">Then: {v.dueItems.slice(1).map(d => `${d.label.toLowerCase()} ${d.date}`).join(', ')}</span>
                )}
              </div>
            </button>
          </li>
        )
      })}
    </ul>
  )
}
