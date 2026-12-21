// Opens the dashboard with sample data: no Docker, WSL2, model or API key.
// Usage: npm run demo   (then open the printed http://localhost address)
//
// Everything here is invented sample data served from memory on loopback.
// Nothing is installed, started or changed, and write actions are refused.
import { createServer as createHttpServer } from 'node:http'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import path from 'node:path'
import { createServer as createViteServer } from 'vite'

const dashboard = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const config = path.resolve(dashboard, '../../../config')
const readJson = name => JSON.parse(readFileSync(path.join(config, name), 'utf8'))

const started = Date.now()
const wave = (base, spread, seconds) => Math.round((base + spread * Math.sin(Date.now() / 1000 / seconds)) * 10) / 10

const services = [
  ['llama-server', 'llama-server (LLM Inference)', 8080, true, 'healthy'],
  ['dashboard-api', 'Dashboard API (System Status)', 3002, true, 'healthy'],
  ['litellm', 'LiteLLM (API Gateway)', 4000, true, 'healthy'],
  ['open-webui', 'Open WebUI (Chat)', 3000, true, 'healthy'],
  ['searxng', 'SearXNG (Web Search)', 8888, false, 'healthy'],
  ['qdrant', 'Qdrant (Vector DB)', 6333, false, 'healthy'],
  ['n8n', 'n8n (Workflows)', 5678, false, 'healthy'],
  ['whisper', 'Whisper (STT)', 9000, false, 'healthy'],
  ['tts', 'Kokoro (TTS)', 8880, false, 'degraded'],
  ['comfyui', 'ComfyUI (Image Generation)', 8188, false, 'down'],
  ['privacy-shield', 'Privacy Shield (PII Protection)', 8085, false, 'healthy'],
  ['token-spy', 'Token Spy (Usage Analytics)', 3005, false, 'healthy'],
].map(([id, name, port, required, status]) => ({ id, name, port, required, status, uptime: 7200 }))

const VRAM_GB = 12
const ACTIVE_MODEL = 'qwen3.5-9b-q4'
const models = readJson('model-library.json').models.map(model => ({
  id: model.id,
  name: model.name,
  size: `${(model.size_mb / 1000).toFixed(1)} GB`,
  sizeGb: Math.round(model.size_mb / 100) / 10,
  vramRequired: model.vram_required_gb,
  contextLength: model.context_length,
  specialty: model.specialty,
  description: model.description,
  quantization: model.quantization,
  tokensPerSec: model.tokens_per_sec_estimate,
  tokensPerSecEstimate: model.tokens_per_sec_estimate,
  publisher: { name: model.name.split(' ')[0] },
  status: model.id === ACTIVE_MODEL ? 'loaded' : 'available',
  recommended: model.id === ACTIVE_MODEL,
  fitsVram: model.vram_required_gb <= VRAM_GB,
}))
const activeModel = models.find(model => model.status === 'loaded')

const running = new Set(['actual-budget', 'n8n', 'searxng', 'qdrant', 'open-webui'])
const extensions = readJson('extensions-catalog.json').extensions.map(extension => ({
  ...extension,
  source: 'library',
  installable: true,
  status: running.has(extension.id) ? 'enabled' : 'not_installed',
}))

const day = offset => new Date(started - offset * 86_400_000).toISOString().slice(0, 10)
function usage(start, end) {
  const count = Math.max(1, Math.min(90, Math.round((Date.parse(end) - Date.parse(start)) / 86_400_000) + 1 || 1))
  const daily = Array.from({ length: count }, (_, index) => {
    const input = 9000 + ((index * 7919) % 14000)
    return {
      date: day(count - 1 - index), spend_usd: 0, requests: 14 + ((index * 13) % 40),
      input_tokens: input, output_tokens: Math.round(input * 0.38), cache_read_tokens: Math.round(input * 0.2), cache_write_tokens: 0,
    }
  })
  const sum = key => daily.reduce((total, row) => total + row[key], 0)
  const input = sum('input_tokens'); const output = sum('output_tokens'); const cached = sum('cache_read_tokens')
  return {
    period: { start, end }, source: { name: 'token-spy', status: 'ok', detail: null }, daily, points: daily,
    summary: {
      spend_usd: 0, requests: sum('requests'), input_tokens: input, output_tokens: output, cache_read_tokens: cached, cache_write_tokens: 0,
      total_tokens: input + output + cached, tracked_providers: 1, billing_providers: 0, local_providers: 1, untracked_providers: 0, paid_cost_usd: 0, local_cost_usd: 0,
    },
    models: [{
      model: activeModel?.name, provider: 'local', service: 'llama-server', cost_source: 'local_zero_cost', requests: sum('requests'),
      input_tokens: input, output_tokens: output, cache_read_tokens: cached, cache_write_tokens: 0, cost_usd: 0,
    }],
    providers: [], services: [],
  }
}

const gpu = (index, name, base) => ({
  index, uuid: `demo-gpu-${index}`, name, memory_used_mb: Math.round(wave(base * 100, 400, 9)), memory_total_mb: VRAM_GB * 1024,
  memory_percent: Math.round(wave(base, 4, 9)), utilization_percent: Math.round(wave(base, 16, 6)), temperature_c: Math.round(wave(58, 4, 11)),
  power_w: Math.round(wave(168, 22, 7)), assigned_services: index ? ['comfyui'] : ['llama-server'],
  memory_usage_available: true, utilization_available: true, temperature_available: true,
})

const reads = {
  '/api/auth/dashboard-session': () => ({ session: false, passwordConfigured: true }),
  '/api/auth/verify-session': () => ({ valid: true, expires_at: Math.floor(Date.now() / 1000) + 40_000 }),
  '/api/setup/status': () => ({ first_run: false, persona: null }),
  '/api/version': () => ({ current: '3.0.0', latest: '3.0.0', update_available: false, check_status: 'checked', checked_at: new Date().toISOString() }),
  '/api/external-links': () => [],
  '/api/status': () => ({
    services, version: '3.0.0', tier: 'Demo', uptime: 7200 + Math.round((Date.now() - started) / 1000),
    inferenceMode: { isRemote: false }, currentModel: activeModel?.name, model: { name: activeModel?.name },
    gpu: { name: 'NVIDIA GeForce RTX 5070 (sample)', gpu_count: 2, vramUsed: wave(7.4, 0.4, 9), vramTotal: VRAM_GB, utilization: Math.round(wave(46, 18, 6)), temperature: Math.round(wave(58, 4, 11)), powerDraw: Math.round(wave(168, 22, 7)) },
    cpu: { percent: Math.round(wave(18, 7, 5)) }, ram: { used_gb: wave(14.2, 0.5, 8), total_gb: 32, percent: 44 },
    inference: { tokensPerSecond: wave(61, 5, 4), lifetimeTokens: 184_220, contextSize: 65_536, loadedModel: activeModel?.name },
  }),
  '/api/features': () => ({ features: [], suggestions: [], summary: { progress: 0 } }),
  '/api/services/resources': () => ({ services: [] }),
  '/api/models': () => ({
    models, gpu: { vramUsed: 7.4, vramTotal: VRAM_GB, vramFree: 4.6 }, currentModel: ACTIVE_MODEL, configuredModel: ACTIVE_MODEL, loadedModel: ACTIVE_MODEL,
    odsMode: 'local', configuredMode: 'local', llmBackend: 'llama-server', recommendationAlternatives: [], hermesMinimumContext: 65_536, pixelMinimumContext: 16_384,
  }),
  '/api/models/download-status': () => ({ status: 'idle' }),
  '/api/extensions/catalog': () => ({
    agent_available: true, extensions,
    summary: { total: extensions.length, installed: running.size, stopped: 0, unhealthy: 0, not_installed: extensions.length - running.size, installing: 0, error: 0, incompatible: 0 },
  }),
  '/api/templates': () => ({ templates: [] }),
  '/api/webui/selection': () => ({ enabled: true, supported: false }),
  '/api/usage/readiness': () => ({
    service_id: 'token-spy', status: 'ready', available: true, configured: true, installed: true, enabled: true, healthy: true,
    service_status: 'healthy', message: 'Usage tracking is ready.', detail: null, actions: {},
  }),
  '/api/usage/timeline': () => usage(day(0), day(0)),
  '/api/usage/report': query => usage(query.get('start') || day(29), query.get('end') || day(0)),
  '/api/gpu/detailed': () => ({ gpus: [gpu(0, 'NVIDIA GeForce RTX 5070 (sample)', 62), gpu(1, 'NVIDIA GeForce RTX 4060 (sample)', 34)], backend: 'nvidia', gpu_count: 2 }),
  '/api/gpu/history': () => {
    const samples = Array.from({ length: 40 }, (_, index) => index)
    const series = base => ({ utilization: samples.map(i => Math.round(base + 14 * Math.sin(i / 4))), memory_percent: samples.map(i => Math.round(base + 3 * Math.sin(i / 7))), temperature: samples.map(i => Math.round(57 + 4 * Math.sin(i / 9))), power_w: samples.map(i => Math.round(165 + 20 * Math.sin(i / 5))) })
    return { timestamps: samples.map(i => new Date(Date.now() - (39 - i) * 5000).toISOString()), gpus: { 0: series(58), 1: series(32) } }
  },
  '/api/gpu/topology': () => ({
    vendor: 'nvidia', gpu_count: 2, driver_version: '591.44', mig_enabled: false,
    gpus: [{ index: 0, name: 'NVIDIA GeForce RTX 5070', memory_gb: 12 }, { index: 1, name: 'NVIDIA GeForce RTX 4060', memory_gb: 12 }],
    links: [{ gpu_a: 0, gpu_b: 1, link_type: 'PHB', link_label: 'PCIe Host Bridge', rank: 30 }],
  }),
  '/api/settings/summary': () => ({ version: '3.0.0', install_date: new Date(started - 9 * 86_400_000).toISOString(), tier: 'Demo', uptime: 7200, services }),
  '/api/storage': () => ({
    models: { formatted: '18.4 GB', gb: 18.4, percent: 1.9 }, vector_db: { formatted: '1.2 GB', gb: 1.2, percent: 0.1 },
    total_data: { formatted: '24.1 GB', gb: 24.1, percent: 2.4 }, disk: { used_gb: 412, total_gb: 1000, percent: 41.2 },
  }),
  '/api/settings/env': () => ({
    path: '.env', agentAvailable: true, issues: [], applyPlan: null, values: { ODS_VERSION: '3.0.0', HOST_LAN_IP: '192.168.1.10' },
    sections: [{ id: 'configuration', title: 'Configuration', keys: ['ODS_VERSION', 'HOST_LAN_IP'] }],
    fields: {
      ODS_VERSION: { key: 'ODS_VERSION', label: 'ODS version', description: 'Used for update compatibility checks.', type: 'string', secret: false, required: false, readOnly: true, default: null },
      HOST_LAN_IP: { key: 'HOST_LAN_IP', label: 'LAN host IP', description: 'Host address exposed to services.', type: 'string', secret: false, required: false, readOnly: false, default: null },
    },
  }),
  [`/api/models/${ACTIVE_MODEL}/profile`]: () => ({ mode: 'observe', modelId: ACTIVE_MODEL, profile: null }),
  '/api/pixel/identity': () => ({ schemaVersion: 1, revision: 0, displayName: 'Portal' }),
  '/api/talk/status': () => ({ capabilities: { text_chat: true, tts: false, audio_message: false } }),
  '/api/pixel/settings': () => ({ configuration: { schemaVersion: 1, revision: 0, preferences: {} }, runtime: { status: 'not-inspected', reason: 'runtime-status-separate' } }),
  '/api/pixel/settings/runtime': () => ({
    schemaVersion: 1, status: 'unavailable', revision: null, settingsRevision: null, appliedRevision: null, capabilities: null,
    pending: null, lastVerifiedAt: null, reason: 'settings-controller-unavailable',
  }),
  '/api/pixel/providers/runtime': () => ({
    schemaVersion: 1, status: 'unavailable', revision: null, providerRevision: null, binding: null, pending: null,
    registrationVerified: null, transportVerified: null, lastVerifiedAt: null, reason: 'provider-controller-unavailable',
  }),
  '/api/pixel/advice-runtime': () => ({ status: 'not-configured', revision: 0, host: 'demo', sourceSha256: null, runtimeId: null, candidates: [], job: null }),
  '/api/pixel/inference-sharing': () => ({
    configuration: { schemaVersion: 1, revision: 0, devices: [], enabled: false },
    activeRoute: {
      catalogId: ACTIVE_MODEL, runtimeModelId: activeModel?.name, routeSeq: 1, contextLength: 65_536,
      capabilities: { chat: true, tools: true, vision: false, agentViable: true },
    },
    transport: { mode: 'loopback-only', defaultPort: 4005, port: 4005 }, runtime: { status: 'stopped' },
  }),
  '/api/pixel/status': () => ({ available: true, model: 'pixel/default' }),
  '/api/pixel/example-projects': () => ({ projects: [] }),
  '/api/pixel/providers': () => ({
    configuration: { schemaVersion: 1, revision: 0, enabled: false, providers: [], roles: { leader: null, backups: [], advisor: null, handoff: null }, policy: { allowCloud: false, maxAttempts: 3, deadlineSeconds: 120 } },
    runtime: { status: 'not-applied' },
  }),
}

const REPLY = [
  'This is the **demo**, so no model is running and this reply is canned.',
  '\n\nOn a real install, Portal answers here with the model on your own PC. Things to look at while you are in the demo:',
  '\n\n- **Dashboard**, **Models** and **Extensions** in the sidebar\n- **Settings → Appearance** for accent colors and wallpapers\n- **Settings → Cursor** for the smooth cursor',
  '\n\n```powershell\n# Install ODS for real from the README\nGet-Content .\\README.md\n```',
]

const NO_CONTEXT = {
  schemaVersion: 1, status: 'missing', sessionRevision: null, context: null, model: null,
  compaction: { status: 'idle', count: 0 }, history: { revision: null, acknowledgedMessages: 0 },
}

function send(response, status, body) {
  response.writeHead(status, { 'content-type': 'application/json', 'cache-control': 'no-store' })
  response.end(JSON.stringify(body))
}

export function createDemoApi() {
  return createHttpServer((request, response) => {
    const url = new URL(request.url, 'http://127.0.0.1')
    request.resume()
    if (request.method === 'POST' && url.pathname === '/api/pixel/chat/stream') {
      response.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-store' })
      const words = REPLY.join('').match(/\S+\s*/g)
      let index = 0
      const timer = setInterval(() => {
        if (index < words.length) response.write(`data: ${JSON.stringify({ choices: [{ delta: { content: words[index++] } }] })}\n\n`)
        else { clearInterval(timer); response.end(`data: ${JSON.stringify({ choices: [{ delta: {}, finish_reason: 'stop' }] })}\n\ndata: [DONE]\n\n`) }
      }, 18)
      response.on('close', () => clearInterval(timer))
      return
    }
    // Reading the size of a conversation is a POST, but it changes nothing.
    if (request.method === 'POST' && url.pathname === '/api/pixel/chat/context') return send(response, 200, NO_CONTEXT)
    const read = request.method === 'GET' ? reads[url.pathname] : null
    if (read) return send(response, 200, read(url.searchParams))
    return send(response, request.method === 'GET' ? 404 : 403, { detail: 'This is the demo with sample data. Install ODS to use this.' })
  })
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const api = createDemoApi()
  await new Promise((resolve, reject) => { api.once('error', reject); api.listen(0, '127.0.0.1', resolve) })
  const port = Number(process.env.ODS_DEMO_PORT) || 3003
  // The proxy only wants a key to exist; it is sent to the sample API above.
  process.env.DASHBOARD_API_KEY = 'demo'
  const vite = await createViteServer({
    root: dashboard,
    configFile: path.join(dashboard, 'vite.config.js'),
    server: { port, strictPort: true, proxy: { '/api': { target: `http://127.0.0.1:${api.address().port}`, changeOrigin: false } } },
  })
  await vite.listen()
  console.log(`\n  ODS demo with sample data: http://localhost:${port}/\n  Press Ctrl+C to stop.\n`)
  for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, async () => { await vite.close(); api.close(); process.exit(0) })
}
