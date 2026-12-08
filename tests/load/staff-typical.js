import http from 'k6/http';
import { sleep } from 'k6';
import { Counter, Trend } from 'k6/metrics';
import crypto from 'k6/crypto';
import encoding from 'k6/encoding';

const BASE = __ENV.BASE || 'http://host.docker.internal:5000';
const HOST = __ENV.HOST_HEADER || 'localhost:5000';
const VUS = Number(__ENV.VUS || 150);
const DURATION = __ENV.DURATION || '3m';
const REDIRECT = 'http://localhost:5173/callback';

const cabinet = new Trend('cabinet_duration', true);
const report = new Trend('report_duration', true);
const server5xx = new Counter('server_5xx');
const failed = new Counter('unexpected_status');

export const options = {
  scenarios: { day: { executor: 'ramping-vus', startVUs: 0, stages: [{ duration: '30s', target: VUS }, { duration: DURATION, target: VUS }, { duration: '10s', target: 0 }] } },
  thresholds: { cabinet_duration: ['p(95)<1000'], report_duration: ['p(95)<5000'], server_5xx: ['count==0'], unexpected_status: ['count==0'] },
};

const hdr = (extra = {}) => ({ headers: { Host: HOST, ...extra }, redirects: 0 });
const form = (o) => Object.entries(o).map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(v)}`).join('&');
const location = (r) => r.headers.Location || r.headers.location;

const ROLES = {
  coach: { cabinet: ['/api/v1/teams', '/api/v1/players?page=1&pageSize=20', '/api/v1/matches', '/api/v1/notifications'], report: ['/api/v1/analytics/dashboards/squad-readiness', '/api/v1/analytics/dashboards/injuries'] },
  sportsscience: { cabinet: ['/api/v1/teams', '/api/v1/players?page=1&pageSize=20', '/api/v1/matches'], report: ['/api/v1/analytics/dashboards/squad-readiness'] },
  ticketmanager: { cabinet: ['/api/v1/matches', '/api/v1/ticketing/sale-events', '/api/v1/notifications'], report: ['/api/v1/analytics/dashboards/ticket-sales', '/api/v1/analytics/dashboards/attendance', '/api/v1/analytics/dashboards/membership'] },
  executive: { cabinet: ['/api/v1/matches', '/api/v1/notifications'], report: ['/api/v1/analytics/dashboards/squad-readiness', '/api/v1/analytics/dashboards/ticket-sales'] },
};

function signIn(role) {
  const verifier = encoding.b64encode(crypto.randomBytes(32), 'rawurl');
  const authorize = `/connect/authorize?${form({ client_id: 'staff-web', redirect_uri: REDIRECT, response_type: 'code', scope: 'openid profile email roles core.api analytics.api ticketing.api', code_challenge: crypto.sha256(verifier, 'base64rawurl'), code_challenge_method: 'S256', state: 's' })}`;
  const jar = http.cookieJar();
  jar.clear(BASE);
  const page = http.get(`${BASE}/Account/Login?ReturnUrl=${encodeURIComponent(authorize)}`, hdr());
  const m = page.body.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
  const post = http.post(`${BASE}/Account/Login?ReturnUrl=${encodeURIComponent(authorize)}`,
    form({ 'Input.Login': `${role}@demo.local`, 'Input.Password': 'Demo-password-2026', ReturnUrl: authorize, __RequestVerificationToken: m && m[1] }),
    hdr({ 'Content-Type': 'application/x-www-form-urlencoded' }));
  let next = location(post);
  let code = null;
  for (let i = 0; i < 4 && next && !code; i++) {
    if (next.startsWith(REDIRECT)) { code = (next.match(/[?&]code=([^&]+)/) || [])[1]; break; }
    next = location(http.get(next.startsWith('http') ? next.replace(/^https?:\/\/[^/]+/, BASE) : `${BASE}${next}`, hdr()));
  }
  if (!code) throw new Error(`Не вдалося увійти: ${role} (${post.status})`);
  const t = http.post(`${BASE}/connect/token`, form({ grant_type: 'authorization_code', client_id: 'staff-web', code, redirect_uri: REDIRECT, code_verifier: verifier }), hdr({ 'Content-Type': 'application/x-www-form-urlencoded' }));
  return JSON.parse(t.body).access_token;
}

export function setup() {
  const tokens = {};
  for (const role of Object.keys(ROLES)) tokens[role] = signIn(role);
  return tokens;
}

export default function (tokens) {
  const names = Object.keys(ROLES);
  const role = names[__VU % names.length];
  const isReport = Math.random() < 0.2;
  const paths = ROLES[role][isReport ? 'report' : 'cabinet'];
  const path = paths[Math.floor(Math.random() * paths.length)];
  const r = http.get(`${BASE}${path}`, { ...hdr({ Authorization: `Bearer ${tokens[role]}` }), tags: { name: path.split('?')[0] } });
  (isReport ? report : cabinet).add(r.timings.duration);
  if (r.status >= 500) server5xx.add(1);
  if (r.status !== 200) failed.add(1);
  sleep(1 + Math.random() * 2);
}
