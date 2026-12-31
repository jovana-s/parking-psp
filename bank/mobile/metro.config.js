const fs = require('node:fs')
const http = require('node:http')
const https = require('node:https')
const path = require('node:path')
const { getDefaultConfig } = require('expo/metro-config')

// Development: the phone reaches only the Expo server, which passes the calls of the app on to the bank on this computer, the
// same way Vite does for the parking UI. The bank itself is not open to the network. Only the app's own endpoints are passed on.
// With BANK=https it is the bank of the whole system (docker-compose.yml in the root), otherwise the one run for development.
const BANK = process.env.BANK === 'https'
  ? {
      client: https,
      port: 443,
      headers: { host: 'bank.localhost' },
      servername: 'bank.localhost',
      ca: fs.readFileSync(path.join(__dirname, '../../nginx/certs/ca.pem')),
    }
  : { client: http, port: 5103, headers: { host: '127.0.0.1' } }
const APP_ENDPOINTS = '/api/v1/mobile/'

function passToBank(request, response) {
  const { client, headers, ...address } = BANK
  const options = { ...address, host: '127.0.0.1', path: request.url, method: request.method, headers: { ...request.headers, ...headers } }
  const call = client.request(options, (answer) => {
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
