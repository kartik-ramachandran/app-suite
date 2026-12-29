import type { CSSProperties } from 'react'
import type { Icon } from '@phosphor-icons/react/dist/lib/types'
import { ArrowLeftIcon } from '@phosphor-icons/react/dist/csr/ArrowLeft'
import { CalendarDotsIcon } from '@phosphor-icons/react/dist/csr/CalendarDots'
import { CameraIcon } from '@phosphor-icons/react/dist/csr/Camera'
import { CarIcon } from '@phosphor-icons/react/dist/csr/Car'
import { ChartLineUpIcon } from '@phosphor-icons/react/dist/csr/ChartLineUp'
import { CheckCircleIcon } from '@phosphor-icons/react/dist/csr/CheckCircle'
import { DoorIcon } from '@phosphor-icons/react/dist/csr/Door'
import { FileCsvIcon } from '@phosphor-icons/react/dist/csr/FileCsv'
import { FilePdfIcon } from '@phosphor-icons/react/dist/csr/FilePdf'
import { FirstAidKitIcon } from '@phosphor-icons/react/dist/csr/FirstAidKit'
import { FolderOpenIcon } from '@phosphor-icons/react/dist/csr/FolderOpen'
import { GarageIcon } from '@phosphor-icons/react/dist/csr/Garage'
import { GasPumpIcon } from '@phosphor-icons/react/dist/csr/GasPump'
import { GaugeIcon } from '@phosphor-icons/react/dist/csr/Gauge'
import { HeartIcon } from '@phosphor-icons/react/dist/csr/Heart'
import { HeartbeatIcon } from '@phosphor-icons/react/dist/csr/Heartbeat'
import { HouseIcon } from '@phosphor-icons/react/dist/csr/House'
import { InfoIcon } from '@phosphor-icons/react/dist/csr/Info'
import { LightbulbIcon } from '@phosphor-icons/react/dist/csr/Lightbulb'
import { LinkIcon } from '@phosphor-icons/react/dist/csr/Link'
import { MoonIcon } from '@phosphor-icons/react/dist/csr/Moon'
import { PackageIcon } from '@phosphor-icons/react/dist/csr/Package'
import { PawPrintIcon } from '@phosphor-icons/react/dist/csr/PawPrint'
import { PencilSimpleIcon } from '@phosphor-icons/react/dist/csr/PencilSimple'
import { PillIcon } from '@phosphor-icons/react/dist/csr/Pill'
import { PlusIcon } from '@phosphor-icons/react/dist/csr/Plus'
import { PrinterIcon } from '@phosphor-icons/react/dist/csr/Printer'
import { ReceiptIcon } from '@phosphor-icons/react/dist/csr/Receipt'
import { ScanIcon } from '@phosphor-icons/react/dist/csr/Scan'
import { ShieldCheckIcon } from '@phosphor-icons/react/dist/csr/ShieldCheck'
import { SignOutIcon } from '@phosphor-icons/react/dist/csr/SignOut'
import { SunIcon } from '@phosphor-icons/react/dist/csr/Sun'
import { ToolboxIcon } from '@phosphor-icons/react/dist/csr/Toolbox'
import { TrashIcon } from '@phosphor-icons/react/dist/csr/Trash'
import { WarningCircleIcon } from '@phosphor-icons/react/dist/csr/WarningCircle'
import { WrenchIcon } from '@phosphor-icons/react/dist/csr/Wrench'
import { XIcon } from '@phosphor-icons/react/dist/csr/X'

// The pages name Bootstrap Icons classes ("bi bi-trash"); this app draws Phosphor.
// "-fill" names use the filled weight. Unknown names draw nothing.
const ICONS: Record<string, Icon> = {
  'arrow-left': ArrowLeftIcon, 'box-seam': PackageIcon, 'calendar-event': CalendarDotsIcon, camera: CameraIcon,
  capsule: PillIcon, car: CarIcon, 'check2-circle': CheckCircleIcon, 'clipboard-heart': FirstAidKitIcon, 'door-open': DoorIcon,
  'exclamation-circle': WarningCircleIcon, 'file-earmark-pdf': FilePdfIcon, 'filetype-csv': FileCsvIcon,
  'folder2-open': FolderOpenIcon, 'fuel-pump': GasPumpIcon, garage: GarageIcon, 'graph-up': ChartLineUpIcon,
  heart: HeartIcon, 'heart-pulse': HeartbeatIcon, 'house-door': HouseIcon, 'info-circle': InfoIcon, lightbulb: LightbulbIcon,
  'link-45deg': LinkIcon, moon: MoonIcon, package: PackageIcon, 'paw-print': PawPrintIcon, pencil: PencilSimpleIcon,
  'plus-lg': PlusIcon, printer: PrinterIcon, receipt: ReceiptIcon, 'shield-check': ShieldCheckIcon, 'sign-out': SignOutIcon,
  speedometer2: GaugeIcon, sun: SunIcon, tools: ToolboxIcon, trash: TrashIcon, 'upc-scan': ScanIcon, wrench: WrenchIcon, 'x-lg': XIcon,
}

interface Props { className?: string; style?: CSSProperties; title?: string }

/** `<PhosphorIcon className="bi bi-trash" />`: decorative unless given a title. */
export default function PhosphorIcon({ className = '', style, title }: Props) {
  const name = className.split(/\s+/).find(c => c.startsWith('bi-'))?.slice(3) ?? ''
  const fill = name.endsWith('-fill')
  const IconComponent = ICONS[fill ? name.slice(0, -5) : name]
  return (
    <i className={className} style={style} aria-hidden={title ? undefined : true} title={title} role={title ? 'img' : undefined} aria-label={title}>
      {IconComponent && <IconComponent size="1em" weight={fill ? 'fill' : 'regular'} />}
    </i>
  )
}
