const { spawn } = require('child_process')
const fs = require('fs')
const path = require('path')
const electron = require('electron')
const branded = path.join(path.dirname(electron), 'Atrium.exe')
const executable = process.platform === 'win32' && fs.existsSync(branded) ? branded : electron
const child = spawn(executable, [path.resolve(__dirname, '..'), ...process.argv.slice(2)], { stdio: 'inherit' })
child.on('error', error => { console.error(error.message); process.exitCode = 1 })
child.on('exit', code => { process.exitCode = code ?? 1 })
