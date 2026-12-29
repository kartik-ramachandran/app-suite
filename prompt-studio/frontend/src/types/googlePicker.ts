// The slice of Google's gapi loader, Identity Services token client and Drive
// Picker (all loaded at runtime from apis.google.com) that FileUpload uses.

export interface GoogleTokenResponse { access_token?: string }

export interface GoogleTokenClient { requestAccessToken(): void }

export interface GooglePickerDoc { id: string; name: string; mimeType: string }

export interface GooglePickerResponse { action: string; docs: GooglePickerDoc[] }

export interface GooglePicker { setVisible(visible: boolean): void }

export interface GooglePickerBuilder {
  addView(view: unknown): GooglePickerBuilder
  setOAuthToken(token: string): GooglePickerBuilder
  setCallback(cb: (data: GooglePickerResponse) => void | Promise<void>): GooglePickerBuilder
  setMaxItems(n: number): GooglePickerBuilder
  build(): GooglePicker
}

export interface GoogleGlobal {
  accounts?: {
    oauth2?: {
      initTokenClient(config: { client_id: string; scope: string; callback: (response: GoogleTokenResponse) => void }): GoogleTokenClient
    }
  }
  picker: {
    PickerBuilder: new () => GooglePickerBuilder
    ViewId: { DOCS: unknown }
  }
}

export interface GapiGlobal { load(api: string, callback: () => void): void }

declare global {
  interface Window {
    gapi?: GapiGlobal
    google?: GoogleGlobal
  }
}
