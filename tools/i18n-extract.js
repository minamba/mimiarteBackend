// Textes du serveur à traduire → Shared/Locales/_keys.json, puis contrôle des dictionnaires.
// Usage : node tools/i18n-extract.js            (extraction + bilan par langue)
//         node tools/i18n-extract.js --check de (détail des problèmes d'une langue)
// Sources : T("…") / Texts.T(lang, "…") dans l'Api et le serveur de connexion (hors admin),
//           et les messages renvoyés au site par l'Api : message = "…", Invalid("…"), Conflict("…"), NotFound("…").
const fs = require('fs');
const path = require('path');

const ROOT = path.join(__dirname, '..');
const DIRS = ['Mimiarte', 'Mimiarte.IdentityServer', 'Shared', 'Mimiarte.Domain'];
const SKIP = /[\\/](bin|obj|Migrations|Admin|node_modules)[\\/]|Admin\w*Controller\.cs$/;
const STR = '"((?:[^"\\\\]|\\\\.)*)"';
const PATTERNS = [
  new RegExp(`(?:\\bT|Texts\\.T)\\(\\s*(?:[\\w.?!]+\\s*,\\s*)?${STR}`, 'g'),
  new RegExp(`\\bTk\\(\\s*${STR}`, 'g'),
  // Noms des pays (Shared/Countries.cs), traduits à l'affichage : ("FR", "France", "+33").
  new RegExp(`\\("[A-Z]{2}",\\s*${STR},`, 'g'),
];
const API_PATTERNS = [
  new RegExp(`\\bmessage\\s*=\\s*${STR}`, 'g'),
  new RegExp(`\\.(?:Invalid|Conflict|NotFound|Forbidden)\\(\\s*${STR}`, 'g'),
  // Messages de validation renvoyés tels quels (« return "Indiquez votre nom."; »), phrases complètes seulement.
  new RegExp(`\\breturn\\s+"((?:[^"\\\\]|\\\\.)* (?:[^"\\\\]|\\\\.)*[.!?…»])"\\s*;`, 'g'),
  new RegExp(`\\?\\s*"((?:[^"\\\\]|\\\\.)* (?:[^"\\\\]|\\\\.)*[.!?…»])"\\s*:`, 'g'),
];
const keys = new Set();
const unescape = (s) => s.replace(/\\"/g, '"').replace(/\\n/g, '\n').replace(/\\\\/g, '\\');

const walk = (dir, api) => {
  for (const f of fs.readdirSync(dir)) {
    const p = path.join(dir, f);
    const isDir = fs.statSync(p).isDirectory();
    if (SKIP.test(p + (isDir ? path.sep : ''))) continue;
    if (isDir) { walk(p, api); continue; }
    if (!/\.(cs|cshtml)$/.test(f)) continue;
    const s = fs.readFileSync(p, 'utf8');
    for (const re of [...PATTERNS, ...(api ? API_PATTERNS : [])]) {
      let m;
      re.lastIndex = 0;
      while ((m = re.exec(s))) {
        // Chaîne interpolée C# ($"…") : pas une clé fixe.
        const quoteAt = m.index + m[0].length - m[1].length - 2;
        if (s[quoteAt] === '$' || s[quoteAt - 1] === '$') continue;
        if (/[a-zàâçéèêëîïôûùüÿœ]/i.test(m[1])) keys.add(unescape(m[1]));
      }
    }
  }
};
for (const d of DIRS) walk(path.join(ROOT, d), d === 'Mimiarte' || d === 'Mimiarte.Domain');

const sorted = [...keys].sort((a, b) => a.localeCompare(b, 'fr'));
const LOC = path.join(ROOT, 'Shared', 'Locales');
fs.writeFileSync(path.join(LOC, '_keys.json'), `${JSON.stringify(sorted, null, 2)}\n`);
const vars = (x) => (x.match(/\{\w+\}/g) || []).sort().join(',');
const only = process.argv[2] === '--check' ? process.argv[3] : null;
console.log(`${sorted.length} textes du serveur à traduire`);
let bad = 0;
for (const lang of ['en', 'de', 'es', 'it', 'ar', 'zh']) {
  if (only && lang !== only) continue;
  const dict = JSON.parse(fs.readFileSync(path.join(LOC, `${lang}.json`), 'utf8'));
  const missing = sorted.filter((k) => !dict[k]);
  const wrongVars = sorted.filter((k) => dict[k] && vars(k) !== vars(dict[k]));
  bad += missing.length + wrongVars.length;
  console.log(`${lang} : ${sorted.length - missing.length}/${sorted.length} traduits, ${wrongVars.length} variable(s) différente(s)`);
  if (only) [...missing.map((k) => `MANQUANT : ${k}`), ...wrongVars.map((k) => `VARIABLES : ${k}`)].slice(0, 40).forEach((l) => console.log(l));
}
process.exit(only && bad ? 1 : 0);
