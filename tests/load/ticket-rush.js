import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Trend } from 'k6/metrics';
import crypto from 'k6/crypto';
import encoding from 'k6/encoding';

const BASE = __ENV.BASE || 'http://host.docker.internal:5000';
const HOST = __ENV.HOST_HEADER || 'localhost:5000';
const VUS = Number(__ENV.VUS || 100);
const DURATION = __ENV.DURATION || '2m';
const SECTORS = (__ENV.SECTORS || 'A,B,C,D,E,F').split(',');
const API = `${BASE}/api/v1/ticketing`;
const REDIRECT = 'http://localhost:5174/callback';

const purchase = new Trend('purchase_duration', true);
const server5xx = new Counter('server_5xx');
const purchases = new Counter('purchases_ok');
const conflicts = new Counter('seat_conflicts');
const notAdmitted = new Counter('queue_not_admitted');

export const options = {
  scenarios: { rush: { executor: 'ramping-vus', startVUs: 0, stages: [{ duration: '30s', target: VUS }, { duration: DURATION, target: VUS }, { duration: '10s', target: 0 }], gracefulRampDown: '20s' } },
  thresholds: { server_5xx: ['count==0'], purchase_duration: ['p(95)<2000'], purchases_ok: ['count>0'] },
};

const hdr = (extra = {}) => ({ headers: { Host: HOST, ...extra }, redirects: 0 });
const form = (o) => Object.entries(o).map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(v)}`).join('&');
const antiforgery = (html) => (html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/) || html.match(/value="([^"]+)"[^>]*name="__RequestVerificationToken"/) || [])[1];
const loc = (r) => r.headers.Location || r.headers.location;

function count5xx(r) { if (r.status >= 500) server5xx.add(1); return r; }

/** Подія продажу для тесту: перша відкрита. */
export function setup() {
  const r = http.get(`${API}/sale-events`, hdr());
  const ev = JSON.parse(r.body).find((e) => e.status === 'Open');
  if (!ev) throw new Error('Немає відкритої події продажу');
  const seats = {};
  for (const code of SECTORS) {
    const s = http.get(`${API}/sale-events/${ev.id}/seat-map/${code}`, hdr());
    if (s.status === 200) seats[code] = JSON.parse(s.body).filter((x) => x.status === 'Available').map((x) => x.seatId);
  }
  return { eventId: ev.id, seats };
}

/** Реєстрація + вхід (code + PKCE); повертає access token. */
function signUp(email) {
  const verifier = encoding.b64encode(crypto.randomBytes(32), 'rawurl');
  const challenge = crypto.sha256(verifier, 'base64rawurl');
  const authz = `/connect/authorize?${form({ client_id: 'fan-web', redirect_uri: REDIRECT, response_type: 'code', scope: 'openid profile email ticketing.api', code_challenge: challenge, code_challenge_method: 'S256', state: 's' })}`;
  const returnUrl = authz;
  const page = http.get(`${BASE}/Account/Register?ReturnUrl=${encodeURIComponent(returnUrl)}`, hdr());
  count5xx(page);
  const tok = antiforgery(page.body);
  const post = count5xx(http.post(`${BASE}/Account/Register`, form({ 'Input.Email': email, 'Input.Password': 'Load-test-password-2026', ReturnUrl: returnUrl, __RequestVerificationToken: tok }),
    hdr({ 'Content-Type': 'application/x-www-form-urlencoded' })));
  let next = loc(post);
  let code = null;
  for (let i = 0; i < 4 && next && !code; i++) {
    if (next.startsWith(REDIRECT)) { code = (next.match(/[?&]code=([^&]+)/) || [])[1]; break; }
    const r = count5xx(http.get(next.startsWith('http') ? next.replace(/^https?:\/\/[^/]+/, BASE) : `${BASE}${next}`, hdr()));
    next = loc(r);
  }
  if (!code) return null;
  const t = count5xx(http.post(`${BASE}/connect/token`, form({ grant_type: 'authorization_code', client_id: 'fan-web', code, redirect_uri: REDIRECT, code_verifier: verifier }),
    hdr({ 'Content-Type': 'application/x-www-form-urlencoded' })));
  return t.status === 200 ? JSON.parse(t.body).access_token : null;
}

let token = null;

export default function (data) {
  if (!token) {
    token = signUp(`load-${__VU}-${Date.now()}@load.test`);
    if (!token) { sleep(2); return; }
  }
  const auth = (extra = {}) => hdr({ Authorization: `Bearer ${token}`, 'Content-Type': 'application/json', ...extra });

  const q = count5xx(http.post(`${API}/sale-events/${data.eventId}/queue`, null, auth()));
  if (q.status !== 200) { sleep(1); return; }
  const qt = JSON.parse(q.body).queueToken;
  let adm = null;
  for (let i = 0; i < 60 && !adm; i++) {
    const p = count5xx(http.get(`${API}/queue/${qt}`, auth()));
    if (p.status === 200) { const j = JSON.parse(p.body); if (j.admitted) adm = j.admissionToken; }
    if (!adm) sleep(2);
  }
  if (!adm) { notAdmitted.add(1); return; }

  const code = SECTORS[Math.floor(Math.random() * SECTORS.length)];
  const pool = data.seats[code] || [];
  if (pool.length === 0) return;
  const seat = pool[Math.floor(Math.random() * pool.length)];
  const t0 = Date.now();
  const h = count5xx(http.post(`${API}/holds`, JSON.stringify({ saleEventId: data.eventId, seatIds: [seat] }), auth({ 'X-Admission-Token': adm })));
  if (h.status === 409 || h.status === 422) { conflicts.add(1); return; }
  if (!check(h, { 'hold 201': (r) => r.status === 201 })) return;
  const holdId = JSON.parse(h.body).holdId;
  const o = count5xx(http.post(`${API}/orders`, JSON.stringify({ holdId }), auth({ 'Idempotency-Key': `load-${__VU}-${__ITER}-${holdId}` })));
  purchase.add(Date.now() - t0);
  if (!check(o, { 'order 201': (r) => r.status === 201 })) return;
  const { paymentUrl } = JSON.parse(o.body);

  const pg = http.get(paymentUrl.replace(/^https?:\/\/[^/]+/, BASE), hdr());
  const m = pg.body && pg.body.match(/pay\('success','([^']+)'\)/);
  const ref = paymentUrl.split('/').pop();
  if (m) {
    const cb = count5xx(http.post(`${API}/payments/callback/fake`, JSON.stringify({ paymentRef: ref, status: 'success', signature: m[1] }), hdr({ 'Content-Type': 'application/json' })));
    if (check(cb, { 'callback ok': (r) => r.status === 200 || r.status === 204 })) purchases.add(1);
  }
  sleep(1);
}
