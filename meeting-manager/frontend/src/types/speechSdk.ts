// The slice of the Azure Speech SDK (loaded at runtime from aka.ms/csspeech,
// so there is no npm package to take types from) that AvatarPanel uses.

export interface SpeechResult {
  reason?: number
  errorDetails?: string
  text?: string
}

export interface SpeechConfig {
  speechSynthesisVoiceName: string
}

export interface AvatarSynthesizer {
  speakTextAsync(text: string, onResult: (result: SpeechResult) => void, onError: (err: unknown) => void): void
  startAvatarAsync(peerConnection: RTCPeerConnection): Promise<SpeechResult>
  stopAvatarAsync(): Promise<unknown>
  close(): void
}

export interface SpeechRecognizer {
  recognized?: (sender: unknown, event: { result?: SpeechResult }) => void | Promise<void>
  startContinuousRecognitionAsync(): void
  stopContinuousRecognitionAsync(): void
  close(): void
}

export interface SpeechSdk {
  ResultReason: { SynthesizingAudioCompleted: number; Canceled: number }
  SpeechConfig: { fromAuthorizationToken(token: string, region: string): SpeechConfig }
  AvatarConfig: new (character: string, style: string) => unknown
  AvatarSynthesizer: new (speechConfig: SpeechConfig, avatarConfig: unknown) => AvatarSynthesizer
  AudioConfig: { fromDefaultMicrophoneInput(): unknown }
  SpeechRecognizer: new (speechConfig: SpeechConfig, audioConfig: unknown) => SpeechRecognizer
}

declare global {
  interface Window {
    SpeechSDK?: SpeechSdk
  }
}
