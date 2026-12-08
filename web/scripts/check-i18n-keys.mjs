import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const dir = process.argv[2];
if (!dir) { console.error('Usage: check-i18n-keys.mjs <locales dir>'); process.exit(2); }

const flat = (o, p = '') => Object.entries(o).flatMap(([k, v]) =>
  v && typeof v === 'object' ? flat(v, `${p}${k}.`) : [`${p}${k}`]);
const load = (n) => new Set(flat(JSON.parse(readFileSync(join(dir, `${n}.json`), 'utf8'))));

const uk = load('uk'), en = load('en');
const missingEn = [...uk].filter((k) => !en.has(k));
const missingUk = [...en].filter((k) => !uk.has(k));
if (missingEn.length || missingUk.length) {
  for (const k of missingEn) console.error(`Відсутній в en.json: ${k}`);
  for (const k of missingUk) console.error(`Відсутній в uk.json: ${k}`);
  process.exit(1);
}
console.log(`i18n OK (${dir}): ${uk.size} ключів`);
