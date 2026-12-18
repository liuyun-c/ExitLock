// The look-back site (scripts/lookback-worker.js) run under Node with fake requests: it answers only
// under its token, gives the address it saw as JSON, serves the browser page, and a copy still carrying
// the placeholder answers nothing. Run by build.yml's lookback-worker job: node <this> <worker.js>
import fs from "fs";
import os from "os";
import { join } from "path";
import { pathToFileURL } from "url";
const tmp = fs.mkdtempSync(join(os.tmpdir(), "lookback-"));
const src = fs.readFileSync(process.argv[2], "utf8").replace("__EXITLOCK_TOKEN__", "0123456789abcdef0123");
fs.writeFileSync(join(tmp, "w.mjs"), src);
const w = (await import(pathToFileURL(join(tmp, "w.mjs")).href)).default;
const mk = (path, method = "GET") => { const r = new Request("https://x.workers.dev" + path, { method, headers: { "cf-connecting-ip": "203.0.113.45" } }); Object.defineProperty(r, "cf", { value: { country: "US", asn: 7922, asOrganization: "Comcast", colo: "SJC" } }); return r; };
let fails = 0; const check = (ok, n) => { console.log((ok ? "PASS " : "FAIL ") + n); if (!ok) fails++; };
let r = await w.fetch(mk("/0123456789abcdef0123/ip")); let j = await r.json();
check(r.status === 200 && j.ip === "203.0.113.45" && j.country === "US" && j.asn === 7922 && r.headers.get("cache-control") === "no-store", "ip json");
r = await w.fetch(mk("/0123456789abcdef0123/")); const html = await r.text();
check(r.status === 200 && html.includes("RTCPeerConnection") && r.headers.get("content-security-policy").includes("connect-src 'self'"), "page");
for (const p of ["/", "/ip", "/wrong/ip", "/0123456789abcdef0123/ip/x", "/0123456789abcdef0123/other"]) check((await w.fetch(mk(p))).status === 404, "404 " + p);
check((await w.fetch(mk("/0123456789abcdef0123/ip", "POST"))).status === 404, "404 POST");
// the page's own script parses as JavaScript
const m = /<script>([\s\S]*)<\/script>/.exec(html); try { new Function(m[1]); check(true, "page script parses"); } catch (e) { check(false, "page script parses: " + e.message); }
// a template still carrying the placeholder answers nothing
fs.writeFileSync(join(tmp, "w0.mjs"), fs.readFileSync(process.argv[2], "utf8"));
const w0 = (await import(pathToFileURL(join(tmp, "w0.mjs")).href)).default;
check((await w0.fetch(mk("/__EXITLOCK_TOKEN__/ip"))).status === 404, "placeholder token answers nothing");
process.exit(fails ? 1 : 0);
