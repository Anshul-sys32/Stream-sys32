"""Local-only CEF compatibility and storage fixture. No external requests."""
import sys
from pathlib import Path
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PAGE = b"""<!doctype html><meta charset=utf-8>
<style>html,body{margin:0;background:transparent}#box{width:40px;height:40px}</style>
<div id="box"></div><script>
(async()=>{
 const prior=localStorage.getItem('sys32-fixture');
 const response=await fetch('/write',{method:'POST',body:'fixture'});
 if(!response.ok)return;
 localStorage.setItem('sys32-fixture','saved');
 document.getElementById('box').style.background=prior?'#00ff00':'#ff0000';
})().catch(()=>{});
</script>"""
ANIMATED = b"""<!doctype html><meta charset=utf-8>
<style>html,body{margin:0;background:transparent}#box{width:40px;height:40px;background:blue}</style>
<div id="box"></div><script>
let i=0;setInterval(()=>{document.getElementById('box').style.background=(++i%2)?'#ffff00':'#0000ff'},400);
</script>"""
LIMITED = b"""<!doctype html><meta charset=utf-8>
<div>Independent test overlay</div><script>fetch('/limited-data').catch(()=>{});</script>"""
counter=Path(sys.argv[1]).with_name("requests.txt")
class Handler(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass
    def do_GET(self):
        if self.path == "/limited-data":
            with counter.open("a",encoding="ascii") as out:
                out.write("429\n")
            self.send_response(429)
            self.send_header("Retry-After","120")
            self.send_header("Cache-Control","no-store")
            self.end_headers()
            return
        if self.path == "/limited":
            with counter.with_name("navigation.txt").open("a",encoding="ascii") as out:
                out.write("navigation\n")
        page={"/":PAGE,"/animated":ANIMATED,"/limited":LIMITED}.get(self.path)
        if page is None:
            self.send_error(404)
            return
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(page)))
        self.end_headers()
        self.wfile.write(page)
    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0"))
        if self.path != "/write" or n != 7 or self.rfile.read(n) != b"fixture":
            self.send_error(400)
            return
        self.send_response(204)
        self.end_headers()
server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
Path(sys.argv[1]).write_text(str(server.server_port), encoding="ascii")
server.serve_forever()
