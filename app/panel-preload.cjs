const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('panel', {
  layout: bounds => ipcRenderer.send('panel:layout', bounds),
  reload: index => ipcRenderer.send('panel:reload', index),
  onState: callback => ipcRenderer.on('panel:state', (_event, state) => callback(state)),
});
