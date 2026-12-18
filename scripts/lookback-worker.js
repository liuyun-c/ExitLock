// ExitLock look-back probe: a Cloudflare Worker on your own free Cloudflare account. It answers
// only under its secret path, and says what the outside world sees of a request: the address it
// came from, that address's country and network. ExitLock's look-back (acceptance page) asks it
// through each way out of your PC; /<token>/ in any browser also lists what WebRTC gives away.
// It keeps nothing: no storage, no logs of its own.
//
// ExitLock fills the token in when it copies this code. Deploy: Cloudflare dashboard > Workers &
// Pages > Create > Worker > Edit code, paste, Deploy; then give ExitLock the worker's address.

const TOKEN = "__EXITLOCK_TOKEN__";

function seen(req) {
  const cf = req.cf || {};
  return {
    ip: req.headers.get("cf-connecting-ip") || "",
    country: cf.country || "",
    asn: cf.asn || 0,
    org: cf.asOrganization || "",
    colo: cf.colo || "",
    http: cf.httpProtocol || "",
    tls: cf.tlsVersion || "",
  };
}

const NOSTORE = { "cache-control": "no-store", "x-content-type-options": "nosniff", "referrer-policy": "no-referrer" };

export default {
  async fetch(req) {
    const url = new URL(req.url);
    const parts = url.pathname.split("/").filter((p) => p.length > 0);
    if (TOKEN.length < 16 || TOKEN.indexOf("__") === 0 || parts[0] !== TOKEN || parts.length > 2 || req.method !== "GET")
      return new Response("Not found", { status: 404, headers: NOSTORE });
    if (parts[1] === "ip")
      return new Response(JSON.stringify(seen(req)), { headers: Object.assign({ "content-type": "application/json" }, NOSTORE) });
    if (parts.length === 1)
      return new Response(PAGE, {
        headers: Object.assign({ "content-type": "text/html; charset=utf-8", "content-security-policy": "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'" }, NOSTORE),
      });
    return new Response("Not found", { status: 404, headers: NOSTORE });
  },
};

// The browser check: the address this browser's request came from, and the addresses WebRTC hands
// out (STUN). ExitLock opens it with #exit=<the overseas exit IP>; the part after # stays in the browser.
const PAGE = `<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>ExitLock look-back</title>
<style>body{font:15px/1.6 system-ui,sans-serif;max-width:640px;margin:32px auto;padding:0 16px;color:#222}
.ok{color:#18794e}.bad{color:#c62828}.warn{color:#a15c00}li{margin:6px 0}code{background:#f2f2f2;padding:1px 4px}</style></head>
<body><h2 id="t">ExitLock look-back</h2><ul id="out"></ul><p id="foot"></p>
<script>
(function () {
  var zh = /^zh/i.test(navigator.language || "");
  function T(a, b) { return zh ? a : b; }
  document.getElementById("t").textContent = T("ExitLock 外部回看", "ExitLock look-back");
  var out = document.getElementById("out");
  function line(cls, text) { var li = document.createElement("li"); li.className = cls; li.textContent = text; out.appendChild(li); }
  var m = /exit=([0-9a-fA-F.:]+)/.exec(location.hash);
  var exit = m ? m[1] : "";
  function mask(ip) {
    if (/^\\d+\\.\\d+\\.\\d+\\.\\d+$/.test(ip)) return ip.replace(/\\.\\d+$/, ".*");
    if (ip.indexOf(":") >= 0) return ip.split(":").slice(0, 3).join(":") + "::*";
    return ip;
  }
  function same(a, b) { return a && b && mask(a) === mask(b); }
  fetch("ip", { cache: "no-store" }).then(function (r) { return r.json(); }).then(function (s) {
    var where = mask(s.ip) + " (" + s.country + (s.org ? ", " + s.org : "") + ")";
    if (!exit) line("warn", T("本页看到的地址：", "This page saw ") + where + T("。从 ExitLock 打开本页可与海外出口对比。", ". Open this page from ExitLock to compare it with the overseas exit."));
    else if (same(s.ip, exit)) line("ok", T("网页请求：外部看到 ", "Page request: the outside sees ") + where + T("，就是海外出口", ", the overseas exit"));
    else line("bad", T("网页请求：外部看到 ", "Page request: the outside sees ") + where + T("，不是海外出口", ", not the overseas exit"));
    rtc(s.ip);
  }).catch(function () { line("bad", T("读取本页看到的地址失败", "Could not read the address this page saw")); rtc(""); });
  function rtc(pageIp) {
    if (!window.RTCPeerConnection) { line("ok", T("WebRTC：此浏览器没有 WebRTC，不会经它泄漏", "WebRTC: this browser has none, so nothing leaks through it")); return; }
    var found = {}, done = false;
    var pc = new RTCPeerConnection({ iceServers: [{ urls: "stun:stun.cloudflare.com:3478" }, { urls: "stun:stun.l.google.com:19302" }] });
    pc.createDataChannel("x");
    pc.onicecandidate = function (e) {
      if (!e.candidate || !e.candidate.candidate) return;
      var p = e.candidate.candidate.split(" ");
      var addr = p[4], typ = p[7];
      if (addr && typ) found[typ + " " + addr] = { typ: typ, addr: addr };
    };
    pc.createOffer().then(function (o) { return pc.setLocalDescription(o); }).catch(function () {});
    setTimeout(function () {
      if (done) return; done = true; pc.close();
      var list = Object.keys(found).map(function (k) { return found[k]; });
      var pub = list.filter(function (c) { return c.typ === "srflx" || c.typ === "relay"; });
      var host = list.filter(function (c) { return c.typ === "host" && !/\\.local$/i.test(c.addr) && !/^(10\\.|192\\.168\\.|172\\.(1[6-9]|2\\d|3[01])\\.|169\\.254\\.|fe80:|fd|fc)/i.test(c.addr); });
      if (pub.length === 0) line("ok", T("WebRTC：拿不到公网地址（UDP 被拦住或已关闭），不会经它泄漏", "WebRTC: no public address comes out (UDP is blocked or WebRTC is limited), so nothing leaks through it"));
      pub.forEach(function (c) {
        var ok = same(c.addr, exit || pageIp);
        line(ok ? "ok" : "bad", T("WebRTC 公网地址：", "WebRTC public address: ") + mask(c.addr) + (ok ? T("，与出口相同", ", the same as the exit") : T("，与出口不同：网站能经 WebRTC 看到它", ", not the exit: a site can see it through WebRTC")));
      });
      host.forEach(function (c) { line("warn", T("WebRTC 交出了本机的公网地址：", "WebRTC hands out a public address of this PC: ") + mask(c.addr)); });
      document.getElementById("foot").textContent = T("地址只显示前几段。回看站不保存任何内容。", "Addresses are shown cut short. The look-back site keeps nothing.");
    }, 5000);
  }
})();
</script></body></html>`;
