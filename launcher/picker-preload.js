// Bridge for the screen picker window only: list sources, return one choice.
const { contextBridge, ipcRenderer } = require('electron')

contextBridge.exposeInMainWorld('picker', {
  sources: () => ipcRenderer.invoke('picker:sources'),
  choose: id => ipcRenderer.send('picker:choose', id || null),
})
