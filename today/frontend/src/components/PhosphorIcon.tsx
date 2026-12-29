import { createElement, type HTMLAttributes } from 'react'
import type { Icon, IconWeight } from '@phosphor-icons/react/dist/lib/types'
import { QuestionIcon } from '@phosphor-icons/react/dist/csr/Question'
import { ArrowClockwiseIcon } from '@phosphor-icons/react/dist/csr/ArrowClockwise'
import { ArrowLeftIcon } from '@phosphor-icons/react/dist/csr/ArrowLeft'
import { ArrowSquareOutIcon } from '@phosphor-icons/react/dist/csr/ArrowSquareOut'
import { BellIcon } from '@phosphor-icons/react/dist/csr/Bell'
import { CalendarDotsIcon } from '@phosphor-icons/react/dist/csr/CalendarDots'
import { CameraIcon } from '@phosphor-icons/react/dist/csr/Camera'
import { ChatCircleIcon } from '@phosphor-icons/react/dist/csr/ChatCircle'
import { CheckCircleIcon } from '@phosphor-icons/react/dist/csr/CheckCircle'
import { ClipboardTextIcon } from '@phosphor-icons/react/dist/csr/ClipboardText'
import { DownloadSimpleIcon } from '@phosphor-icons/react/dist/csr/DownloadSimple'
import { EnvelopeIcon } from '@phosphor-icons/react/dist/csr/Envelope'
import { FlowerIcon } from '@phosphor-icons/react/dist/csr/Flower'
import { GiftIcon } from '@phosphor-icons/react/dist/csr/Gift'
import { IdentificationCardIcon } from '@phosphor-icons/react/dist/csr/IdentificationCard'
import { InfoIcon } from '@phosphor-icons/react/dist/csr/Info'
import { IntersectIcon } from '@phosphor-icons/react/dist/csr/Intersect'
import { ListChecksIcon } from '@phosphor-icons/react/dist/csr/ListChecks'
import { MagnifyingGlassIcon } from '@phosphor-icons/react/dist/csr/MagnifyingGlass'
import { MoonIcon } from '@phosphor-icons/react/dist/csr/Moon'
import { PencilSimpleIcon } from '@phosphor-icons/react/dist/csr/PencilSimple'
import { PhoneIcon } from '@phosphor-icons/react/dist/csr/Phone'
import { PulseIcon } from '@phosphor-icons/react/dist/csr/Pulse'
import { ReceiptIcon } from '@phosphor-icons/react/dist/csr/Receipt'
import { SignOutIcon } from '@phosphor-icons/react/dist/csr/SignOut'
import { SparkleIcon } from '@phosphor-icons/react/dist/csr/Sparkle'
import { SunIcon } from '@phosphor-icons/react/dist/csr/Sun'
import { TrashIcon } from '@phosphor-icons/react/dist/csr/Trash'
import { UploadSimpleIcon } from '@phosphor-icons/react/dist/csr/UploadSimple'
import { UserIcon } from '@phosphor-icons/react/dist/csr/User'
import { UserPlusIcon } from '@phosphor-icons/react/dist/csr/UserPlus'
import { UsersIcon } from '@phosphor-icons/react/dist/csr/Users'
import { WarningIcon } from '@phosphor-icons/react/dist/csr/Warning'
import { WarningCircleIcon } from '@phosphor-icons/react/dist/csr/WarningCircle'
import { XIcon } from '@phosphor-icons/react/dist/csr/X'

type PhosphorIconProps = HTMLAttributes<HTMLElement> & {
  weight?: IconWeight
}

/** The icons this app uses, by their short names ("bi-bell"); only these are bundled. */
const iconMap = new Map<string, Icon>([
  ['bi-receipt', ReceiptIcon],
  ['bi-calendar-event', CalendarDotsIcon],
  ['bi-flower1', FlowerIcon],
  ['bi-list-check', ListChecksIcon],
  ['bi-people', UsersIcon],
  ['bi-bell', BellIcon],
  ['bi-arrow-clockwise', ArrowClockwiseIcon],
  ['bi-stars', SparkleIcon],
  ['bi-sun', SunIcon],
  ['bi-check-circle', CheckCircleIcon],
  ['bi-box-arrow-up-right', ArrowSquareOutIcon],
  ['bi-x-lg', XIcon],
  ['bi-moon', MoonIcon],
  ['bi-box-arrow-right', SignOutIcon],
  ['bi-exclamation-triangle', WarningIcon],
  ['bi-info-circle', InfoIcon],
  ['bi-exclamation-circle', WarningCircleIcon],
  ['bi-gift', GiftIcon],
  ['bi-chat', ChatCircleIcon],
  ['bi-person-plus', UserPlusIcon],
  ['bi-person', UserIcon],
  ['bi-pencil', PencilSimpleIcon],
  ['bi-trash', TrashIcon],
  ['bi-intersect', IntersectIcon],
  ['bi-arrow-left', ArrowLeftIcon],
  ['bi-phone', PhoneIcon],
  ['bi-envelope', EnvelopeIcon],
  ['bi-activity', PulseIcon],
  ['bi-camera', CameraIcon],
  ['bi-upload', UploadSimpleIcon],
  ['bi-person-vcard', IdentificationCardIcon],
  ['bi-clipboard', ClipboardTextIcon],
  ['bi-search', MagnifyingGlassIcon],
  ['bi-download', DownloadSimpleIcon],
])

/**
 * An icon by its short name in the class list (className="bi bi-bell"), drawn
 * with Phosphor. An unknown name renders a question mark and, in development,
 * says so in the console.
 */
export default function PhosphorIcon({ className = '', weight, ...props }: PhosphorIconProps) {
  const iconName = className.split(/\s+/).find((token) => token.startsWith('bi-'))
  const mapped = iconName ? iconMap.get(iconName) : undefined
  if (import.meta.env.DEV && iconName && !mapped) {
    console.warn(`[PhosphorIcon] "${iconName}" is not in the icon map; add it to PhosphorIcon.tsx.`)
  }
  return (
    <i className={`phosphor-icon ${className}`.trim()} {...props}>
      {createElement(mapped || QuestionIcon, { 'aria-hidden': true, focusable: false, size: '1em', weight: weight ?? 'regular' })}
    </i>
  )
}
