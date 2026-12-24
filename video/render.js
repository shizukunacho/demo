// 逐帧导出 JPEG。用法：node render.js 站点根目录 输出目录 [只导出这些秒数,逗号分隔]
const { chromium } = require("playwright"), http = require("http"), fs = require("fs"), path = require("path");
(async () => {
  const [root, dir, only] = process.argv.slice(2), WORKERS = 4;
  const types = { ".html": "text/html", ".png": "image/png", ".jpg": "image/jpeg", ".woff2": "font/woff2" };
  const server = http.createServer((q, r) => fs.readFile(path.join(root, path.normalize(q.url)), (e, d) => { r.writeHead(e ? 404 : 200, { "Content-Type": types[path.extname(q.url)] || "" }); r.end(d); })).listen(0);
  fs.mkdirSync(dir, { recursive: true });
  await Promise.all([...Array(WORKERS).keys()].map(async w => {
    const b = await chromium.launch(), p = await b.newPage({ viewport: { width: 1920, height: 1080 } });
    p.on("pageerror", e => { console.error(e.message); process.exitCode = 1; });
    await p.goto(`http://localhost:${server.address().port}/promo.html`); await p.evaluate(() => ready());
    const frames = only ? only.split(",").map(s => Math.round(s * 60)) : [...Array(42 * 60).keys()];
    for (let i = w; i < frames.length; i += WORKERS) {
      const url = await p.evaluate(async t => { await render(t); return document.getElementById("c").toDataURL("image/jpeg", .95); }, frames[i] / 60 + 1e-6);
      fs.writeFileSync(path.join(dir, String(frames[i]).padStart(5, "0") + ".jpg"), Buffer.from(url.split(",")[1], "base64"));
    }
    await b.close();
  }));
  server.close();
})();
