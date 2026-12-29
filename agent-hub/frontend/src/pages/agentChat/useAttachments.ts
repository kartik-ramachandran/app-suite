import { useCallback, useState } from 'react'
import api from '../../services/api'
import type { Recording } from './types'

/** Context attached to the next message: files, a cloud link and a Signal recording. */
export function useAttachments() {
  const [files, setFiles] = useState<File[]>([])
  const [cloudUrl, setCloudUrl] = useState('')
  const [showCloud, setShowCloud] = useState(false)
  /** The recording being talked to; it stays attached across messages. */
  const [recording, setRecording] = useState<{ id: string; label: string } | null>(null)
  const [recordings, setRecordings] = useState<Recording[]>([])
  const [showPicker, setShowPicker] = useState(false)

  const openPicker = async () => {
    setShowPicker(true)
    try {
      const { data } = await api.get<{ items: Recording[] }>('/interaction/sessions', { params: { take: 50 } })
      setRecordings(data.items ?? [])
    } catch { /* ignore */ }
  }

  const pickRecording = (picked: Recording) => {
    setRecording({ id: picked.sessionId, label: picked.sourceLabel || 'Recording' })
    setShowPicker(false)
  }

  /** Drop what belonged to the message just sent (or the chat just left). */
  const clearSent = useCallback(() => {
    setFiles([])
    setCloudUrl('')
    setShowCloud(false)
  }, [])

  return {
    files,
    setFiles,
    addFiles: (added: File[]) => setFiles(prev => [...prev, ...added]),
    removeFile: (index: number) => setFiles(prev => prev.filter((_, i) => i !== index)),
    cloudUrl, setCloudUrl, showCloud, setShowCloud,
    recording, clearRecording: () => setRecording(null),
    recordings, showPicker, openPicker, closePicker: () => setShowPicker(false), pickRecording,
    clearSent,
  }
}

export type Attachments = ReturnType<typeof useAttachments>
