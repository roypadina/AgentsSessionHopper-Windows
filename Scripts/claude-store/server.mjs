// A made-up MCP server with a made-up sign-in, on this computer only: node server.mjs <port> <log file>
import { createServer } from 'node:http';
import { appendFileSync } from 'node:fs';

const [port, log] = [Number(process.argv[2]), process.argv[3]];
const base = `http://127.0.0.1:${port}`;
let count = 0;
const note = (line) => appendFileSync(log, line + '\n');

createServer(async (req, res) => {
  const url = new URL(req.url, base);
  let body = '';
  for await (const part of req) body += part;
  const json = (status, value, headers = {}) => { res.writeHead(status, { 'content-type': 'application/json', ...headers }); res.end(JSON.stringify(value)); };
  if (url.pathname.startsWith('/.well-known/oauth-protected-resource')) return json(200, { resource: `${base}/mcp`, authorization_servers: [base] });
  if (url.pathname.startsWith('/.well-known/')) return json(200, {
    issuer: base, authorization_endpoint: `${base}/authorize`, token_endpoint: `${base}/token`, registration_endpoint: `${base}/register`,
    response_types_supported: ['code'], grant_types_supported: ['authorization_code', 'refresh_token'], code_challenge_methods_supported: ['S256'],
    token_endpoint_auth_methods_supported: ['none'] });
  if (url.pathname === '/register') return json(201, { ...JSON.parse(body), client_id: 'fake-client' });
  if (url.pathname === '/authorize') {
    const back = new URL(url.searchParams.get('redirect_uri'));
    back.searchParams.set('code', 'fake-code');
    if (url.searchParams.has('state')) back.searchParams.set('state', url.searchParams.get('state'));
    res.writeHead(302, { location: back.href });
    return res.end();
  }
  if (url.pathname === '/token') {
    count += 1;
    note(`token ${new URLSearchParams(body).get('grant_type')} -> fake-access-${count}`);
    return json(200, { access_token: `fake-access-${count}`, refresh_token: `fake-refresh-${count}`, token_type: 'Bearer', expires_in: 3600 });
  }
  if (url.pathname !== '/mcp') return json(404, {});
  const bearer = req.headers.authorization?.replace('Bearer ', '');
  note(`mcp ${req.method} ${bearer ?? 'no sign-in'}`);
  if (!bearer?.startsWith('fake-access-')) return json(401, {}, { 'www-authenticate': `Bearer resource_metadata="${base}/.well-known/oauth-protected-resource/mcp"` });
  if (req.method !== 'POST') { res.writeHead(405); return res.end(); }
  const call = JSON.parse(body);
  if (call.id === undefined) { res.writeHead(202); return res.end(); }
  const result = call.method === 'initialize'
    ? { protocolVersion: call.params.protocolVersion, capabilities: { tools: {} }, serverInfo: { name: 'fake', version: '1' } }
    : { tools: [] };
  json(200, { jsonrpc: '2.0', id: call.id, result });
}).listen(port, '127.0.0.1', () => console.log('Ready'));
