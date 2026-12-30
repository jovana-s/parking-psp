const http = require('node:http')
const { getDefaultConfig } = require('expo/metro-config')

// Development: the phone reaches only the Expo server, which passes the calls of the app on to the bank on this computer, the
// same way Vite does for the parking UI. The bank itself is not open to the network. Only the app's own endpoints are passed on.
const BANK = 'http://127.0.0.1:5103'
const APP_ENDPOINTS = '/api/v1/mobile/'

function passToBank(request, response) {
  const call = http.request(BANK + request.url, { method: request.method, headers: { ...request.headers, host: '127.0.0.1' } }, (answer) => {
    response.writeHead(answer.statusCode, answer.headers)
    answer.pipe(response)
  })
  call.on('error', () => {
    if (!response.headersSent) {
      response.writeHead(502)
    }
    response.end()
  })
  request.pipe(call)
}

const config = getDefaultConfig(__dirname)
config.server.enhanceMiddleware = (metro) => (request, response, next) =>
  request.url.startsWith(APP_ENDPOINTS) ? passToBank(request, response) : metro(request, response, next)

module.exports = config
