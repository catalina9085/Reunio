/* Verifies en.json / ro.json parity and that every translation key used in src exists. */
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "src");
const en = require(path.join(root, "i18n/locales/en.json"));
const ro = require(path.join(root, "i18n/locales/ro.json"));

function flatten(obj, prefix = "", out = {}) {
    for (const [k, v] of Object.entries(obj)) {
        const key = prefix ? `${prefix}.${k}` : k;
        if (v && typeof v === "object") flatten(v, key, out);
        else out[key] = v;
    }
    return out;
}
const fEn = flatten(en);
const fRo = flatten(ro);

let problems = 0;
const fail = (m) => {
    problems++;
    console.log("  ✗ " + m);
};

// Plural suffixes differ per language (en: one/other; ro: one/few/other); compare base keys.
const base = (k) => k.replace(/_(zero|one|two|few|many|other)$/, "");
const baseSet = (f) => new Set(Object.keys(f).map(base));
const bEn = baseSet(fEn);
const bRo = baseSet(fRo);
console.log("Parity:");
for (const k of bEn) if (!bRo.has(k)) fail(`missing in ro: ${k}`);
for (const k of bRo) if (!bEn.has(k)) fail(`missing in en: ${k}`);
for (const [k, v] of Object.entries(fEn)) if (typeof v !== "string" || !v.trim()) fail(`empty en: ${k}`);
for (const [k, v] of Object.entries(fRo)) if (typeof v !== "string" || !v.trim()) fail(`empty ro: ${k}`);

// Plural completeness
for (const [name, f, need] of [["en", fEn, ["one", "other"]], ["ro", fRo, ["one", "few", "other"]]]) {
    const groups = {};
    for (const k of Object.keys(f)) {
        const m = k.match(/^(.*)_(zero|one|two|few|many|other)$/);
        if (m) (groups[m[1]] ||= new Set()).add(m[2]);
    }
    for (const [g, s] of Object.entries(groups)) for (const n of need) if (!s.has(n)) fail(`${name}: plural ${g} missing _${n}`);
}

// Interpolation parity
const vars = (s) => [...String(s).matchAll(/\{\{\s*(\w+)\s*\}\}/g)].map((m) => m[1]).sort().join(",");
for (const k of Object.keys(fEn)) {
    const b = base(k);
    const roKey = fRo[k] !== undefined ? k : Object.keys(fRo).find((x) => base(x) === b);
    if (roKey && vars(fEn[k]) !== vars(fRo[roKey])) {
        // Plural variants may legitimately omit count; only flag non-plural keys.
        // report.unnamed is intentionally given both {species} and {speciesLower}; each language uses one.
        if (k === b && k !== "report.unnamed") fail(`interpolation mismatch: ${k} (${vars(fEn[k])} vs ${vars(fRo[roKey])})`);
    }
}

// Usage scan
function walk(dir, out = []) {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
        const p = path.join(dir, e.name);
        if (e.isDirectory()) walk(p, out);
        else if (/\.(tsx?|jsx?)$/.test(e.name)) out.push(p);
    }
    return out;
}
const files = walk(root);
const keyRe = /(?:\bt|i18n\.t|\w*Key|\w*[Ll]abel\w*)\(?\s*[:=(]?\s*["'`]([a-zA-Z][\w]*(?:\.[\w${}.\-]+)+)["'`]/g;
const used = new Map();
for (const f of files) {
    const src = fs.readFileSync(f, "utf8");
    for (const m of src.matchAll(/["'`]((?:common|app|tabs|enums|status|time|openingHours|validation|errors|home|filters|map|publish|newReport|form|location|photos|report|comments|organization|notifications|account|myReports|saved|settings|signIn|privacy|ai)\.[\w${}.\-]+)["'`]/g)) {
        const k = m[1];
        if (!used.has(k)) used.set(k, path.relative(root, f));
    }
}
console.log("Usage:");
const allKeys = new Set([...bEn]);
for (const [k, file] of used) {
    if (k.includes("${")) {
        // dynamic: require the static prefix to exist as a group
        const prefix = k.split("${")[0];
        const ok = [...allKeys].some((x) => x.startsWith(prefix));
        if (!ok) fail(`dynamic prefix has no keys: ${k} (${file})`);
        continue;
    }
    if (!allKeys.has(k) && ![...Object.keys(fEn)].some((x) => x === k)) fail(`unknown key: ${k} (${file})`);
}
console.log(problems === 0 ? "OK: no problems" : `${problems} problem(s)`);
console.log(`keys en=${Object.keys(fEn).length} ro=${Object.keys(fRo).length}, referenced=${used.size}`);
process.exit(problems ? 1 : 0);
