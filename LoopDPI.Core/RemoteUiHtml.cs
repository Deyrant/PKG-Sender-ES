namespace LoopDPI.Core;

/// <summary>Mobile remote-control page served at GET / and /remote on the PC file server.</summary>
internal static class RemoteUiHtml
{
    public const string Page = """
<!DOCTYPE html>
<html lang="es">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<meta name="apple-mobile-web-app-capable" content="yes">
<title>PKG Sender · remoto</title>
<style>
*{box-sizing:border-box}
body{margin:0;font-family:system-ui,-apple-system,Segoe UI,Roboto,sans-serif;background:#171717;color:#F1F3F8}
header{position:sticky;top:0;z-index:5;background:#202020;border-bottom:1px solid #2A2A2A;padding:12px 14px 10px}
header h1{margin:0;font-size:17px;font-weight:700}
header .sub{margin:4px 0 0;font-size:12px;color:#8B93A5}
#msg{min-height:18px;margin-top:8px;font-size:12px;color:#8B93A5}
#msg.ok{color:#6FCF7B}#msg.err{color:#E06C5B}#msg.busy{color:#4F8EF7}
.tools{display:flex;flex-direction:column;gap:8px;margin-top:10px}
input,select,button{font:inherit}
#q{width:100%;padding:12px 14px;border:0;border-radius:8px;background:#2A2A2A;color:#F1F3F8}
.row{display:flex;gap:8px;flex-wrap:wrap}
.chip{flex:1;min-width:56px;padding:10px 8px;border:0;border-radius:8px;background:#2A2A2A;color:#F1F3F8;font-weight:700;font-size:12px}
.chip.on{background:#4F8EF7;color:#171717}
.chip.sm{flex:0 0 auto;min-width:0;padding:8px 10px;font-size:11px}
select.chip{appearance:none;-webkit-appearance:none;text-align:center}
#status{display:flex;justify-content:space-between;gap:8px;align-items:center;margin-top:10px;font-size:12px;color:#8B93A5}
#status b{color:#F1F3F8}
main{padding:12px 14px 96px}
.card{display:flex;gap:12px;background:#202020;border:1px solid #2A2A2A;border-radius:10px;padding:10px;margin-bottom:10px}
.card img,.ph{width:72px;height:72px;border-radius:8px;object-fit:cover;background:#2A2A2A;flex-shrink:0}
.ph{display:flex;align-items:center;justify-content:center;font-size:28px;opacity:.45}
.meta{flex:1;min-width:0;display:flex;flex-direction:column;gap:4px}
.meta .t{font-weight:700;font-size:14px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.meta .s{font-size:12px;color:#8B93A5}
.badges{display:flex;flex-wrap:wrap;gap:4px;margin-top:2px}
.badge{font-size:10px;font-weight:700;padding:3px 7px;border-radius:4px;background:#2A2A2A;color:#F1F3F8}
.badge.ps5{background:#F1F3F8;color:#171717}
.badge.ps4{background:#0070D1}
.badge.dlc{background:#E8A34C;color:#171717}
.badge.patch{background:#34B595;color:#171717}
.badge.img{background:#A27AD8}
.acts{display:flex;flex-direction:column;gap:6px;justify-content:center}
.acts button{border:0;border-radius:8px;padding:10px 12px;font-weight:700;font-size:12px;background:#4F8EF7;color:#171717;white-space:nowrap}
.acts button.ghost{background:#404040;color:#F1F3F8;font-weight:600}
.acts button:disabled{opacity:.45}
.empty{text-align:center;color:#8B93A5;padding:40px 12px;font-size:14px}
footer{position:fixed;left:0;right:0;bottom:0;background:#202020;border-top:1px solid #2A2A2A;padding:10px 14px calc(10px + env(safe-area-inset-bottom));display:flex;gap:8px}
footer button{flex:1;padding:12px;border:0;border-radius:8px;font-weight:700;font-size:13px}
#btnRefresh{background:#404040;color:#F1F3F8}
#btnPause{background:#E8A34C;color:#171717}
#btnCancel{background:#E06C5B;color:#171717}
</style>
</head>
<body>
<header>
  <h1>PKG Sender · remoto</h1>
  <div class="sub">por Loopayeh · <b style="color:#4F8EF7">modificado por Deyrant</b></div>
  <div class="sub" id="cfg">Conectando…</div>
  <div id="msg"></div>
  <div class="tools">
    <input id="q" type="search" placeholder="Buscar título o ID…" enterkeyhint="search">
    <div class="row" id="plats">
      <button class="chip on" data-p="all">Todos</button>
      <button class="chip" data-p="PS5">PS5</button>
      <button class="chip" data-p="PS4">PS4</button>
    </div>
    <div class="row" id="kinds">
      <button class="chip on" data-k="games">Juegos</button>
      <button class="chip" data-k="images">Imágenes</button>
    </div>
    <div class="row" id="fmts">
      <button class="chip sm on" data-f="Todos">Todos</button>
      <button class="chip sm" data-f="PKG">PKG</button>
      <button class="chip sm" data-f="DLC">DLC</button>
      <button class="chip sm" data-f="ffpfsc">ffpfsc</button>
      <button class="chip sm" data-f="GP5">GP5</button>
      <button class="chip sm" data-f="Exfat">Exfat</button>
      <button class="chip sm" data-f="ZSTD">ZSTD</button>
    </div>
    <div class="row" id="sorts">
      <button class="chip on" data-s="Nombre">Nombre</button>
      <button class="chip" data-s="Tamaño ↓">Tamaño ↓</button>
      <button class="chip" data-s="Tamaño ↑">Tamaño ↑</button>
    </div>
  </div>
  <div id="status"><span id="stLeft">Estado: …</span><span id="stRight"></span></div>
</header>
<main id="list"><div class="empty">Cargando biblioteca…</div></main>
<footer>
  <button id="btnRefresh" type="button">Actualizar</button>
  <button id="btnPause" type="button">Pausar copia</button>
  <button id="btnCancel" type="button">Cancelar copia</button>
</footer>
<script>
const msg=document.getElementById('msg');
const list=document.getElementById('list');
const cfgEl=document.getElementById('cfg');
const stLeft=document.getElementById('stLeft');
const stRight=document.getElementById('stRight');
let all=[], plat='all', kind='games', fmt='Todos', sortMode='Nombre', q='', cfg={pcIp:'',psIp:'',port:9898,shared:false};
function say(t,c){msg.className=c||'';msg.textContent=t||'';}
function esc(s){return (s||'').replace(/[&<>"']/g,c=>({ '&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;' }[c]));}
async function api(path,opt){
  const r=await fetch(path,Object.assign({headers:{'Content-Type':'application/json'}},opt||{}));
  const t=await r.text();
  let j=null; try{j=JSON.parse(t);}catch(e){j={raw:t};}
  if(!r.ok) throw new Error((j&&j.error)||t||('HTTP '+r.status));
  return j;
}
async function loadCfg(){
  cfg=await api('/api/remote/config');
  cfgEl.textContent=cfg.shared
    ?('PC '+cfg.pcIp+' · Consola '+ (cfg.psIp||'¿?') +' · puerto '+cfg.port)
    :('Biblioteca no compartida — en el PC pulsa «Compartir en consola»');
}
async function loadCat(){
  if(!cfg.shared){list.innerHTML='<div class="empty">Activa <b>Compartir en consola</b> en el PC y pulsa Actualizar.</div>';return;}
  all=await api('/catalog');
  render();
}
function matchFormat(g){
  if(!fmt||fmt==='Todos') return true;
  const f=(g.format||'').toLowerCase();
  const name=(g.file||'').toLowerCase();
  if(fmt==='PKG') return f==='pkg' && g.role!=='DLC';
  if(fmt==='DLC') return g.role==='DLC';
  if(fmt==='ffpfsc') return f==='ffpfsc';
  if(fmt==='GP5') return f==='gp5'||f==='folder'||name.indexOf('gp5')>=0||name.endsWith('.gp5');
  if(fmt==='Exfat') return f==='exfat';
  if(fmt==='ZSTD') return f==='zstd'||f==='zst'||name.endsWith('.zstd')||name.endsWith('.zst')||name.indexOf('zstd')>=0;
  return true;
}
function match(g){
  if(plat==='PS5'&&g.platform!=='PS5')return false;
  if(plat==='PS4'&&g.platform!=='PS4')return false;
  if(!matchFormat(g))return false;
  const isImg=g.format&&g.format!=='pkg';
  if(kind==='games'&&isImg)return false;
  if(kind==='images'&&!isImg)return false;
  if(q){
    const hay=((g.title||'')+' '+(g.titleId||'')+' '+(g.file||'')).toLowerCase();
    if(hay.indexOf(q)<0)return false;
  }
  return true;
}
function famCount(key){
  let n=0; for(const g of all){ if(g.familyKey===key && g.format==='pkg') n++; } return n;
}
function sortRows(rows){
  const copy=rows.slice();
  if(sortMode==='Tamaño ↓') copy.sort((a,b)=>(b.size||0)-(a.size||0)||(a.title||'').localeCompare(b.title||'',undefined,{sensitivity:'base'}));
  else if(sortMode==='Tamaño ↑') copy.sort((a,b)=>(a.size||0)-(b.size||0)||(a.title||'').localeCompare(b.title||'',undefined,{sensitivity:'base'}));
  else copy.sort((a,b)=>(a.title||'').localeCompare(b.title||'',undefined,{sensitivity:'base'}));
  return copy;
}
function render(){
  const games=sortRows(all.filter(match));
  if(!games.length){list.innerHTML='<div class="empty">Sin resultados.</div>';return;}
  const seen=new Set();
  let html='';
  for(const g of games){
    if(kind==='games' && g.role==='Game' && g.familyKey && !g.familyKey.startsWith('FILE:')){
      if(seen.has(g.familyKey)) continue;
      seen.add(g.familyKey);
    } else if(kind==='games' && (g.role==='Patch'||g.role==='DLC')){
      /* shown via family of base; skip orphans unless no base in filter */
      const hasBase=all.some(x=>x.familyKey===g.familyKey&&x.role==='Game'&&match(x));
      if(hasBase) continue;
    }
    const isImg=g.format&&g.format!=='pkg';
    const cover=g.hasIcon?('<img src="/icon/'+encodeURIComponent(g.id)+'" alt="">'):('<div class="ph">📦</div>');
    let badges='<span class="badge '+(g.platform==='PS4'?'ps4':'ps5')+'">'+(g.platform||'')+'</span>';
    if(g.role==='DLC') badges+='<span class="badge dlc">DLC</span>';
    if(g.role==='Patch') badges+='<span class="badge patch">Update</span>';
    if(isImg) badges+='<span class="badge img">'+(g.format||'IMG').toUpperCase()+'</span>';
    let acts='';
    if(isImg){
      acts='<button data-copy="'+esc(g.id)+'">Copiar</button>';
    } else {
      acts='<button data-install="'+esc(g.id)+'">Instalar</button>';
      const n=famCount(g.familyKey);
      if(g.role==='Game' && n>1)
        acts+='<button class="ghost" data-all="'+esc(g.familyKey)+'">Todo ('+n+')</button>';
    }
    const sub=[g.titleId,g.version?('v'+g.version):'',g.sizeText].filter(Boolean).join(' · ');
    html+='<div class="card">'+cover+'<div class="meta"><div class="t">'+esc(g.title)+'</div><div class="s">'+esc(sub)+'</div><div class="badges">'+badges+'</div></div><div class="acts">'+acts+'</div></div>';
  }
  list.innerHTML=html||'<div class="empty">Sin resultados.</div>';
}
async function installId(id){
  say('Encolando instalación…','busy');
  try{
    const j=await api('/api/remote/install',{method:'POST',body:JSON.stringify({id:id})});
    say(j.message||'Enviado a la consola.','ok');
    pollStatus();
  }catch(e){say(String(e.message||e),'err');}
}
async function installAll(key){
  say('Encolando familia…','busy');
  try{
    const j=await api('/api/remote/install-all',{method:'POST',body:JSON.stringify({familyKey:key})});
    say(j.message||('Encolados '+j.count),'ok');
    pollStatus();
  }catch(e){say(String(e.message||e),'err');}
}
async function copyId(id){
  say('Iniciando copia a homebrew…','busy');
  try{
    const j=await api('/api/remote/copy',{method:'POST',body:JSON.stringify({id:id})});
    say(j.message||'Copia iniciada.','ok');
    pollStatus();
  }catch(e){say(String(e.message||e),'err');}
}
let pullPaused=false;
async function pollStatus(){
  try{
    const j=await api('/api/remote/status');
    const pauseBtn=document.getElementById('btnPause');
    if(!j.online){stLeft.textContent='Consola: sin conexión';stRight.textContent='';pauseBtn.textContent='Pausar copia';return;}
    let left='Consola: en línea';
    if(j.busy) left='Consola: instalando…';
    pullPaused=!!j.pullPaused;
    if(j.pull){
      const pct=j.pullWant>0?Math.min(100,Math.round(j.pullGot*100/j.pullWant)):0;
      left=(pullPaused?'Copia en pausa: ':'Copiando: ')+(j.pullName||'archivo')+' '+pct+'%';
    }
    pauseBtn.textContent=pullPaused?'Reanudar copia':'Pausar copia';
    stLeft.textContent=left;
    stRight.textContent=j.psIp||'';
  }catch(e){stLeft.textContent='Estado no disponible';}
}
list.addEventListener('click',ev=>{
  const b=ev.target.closest('button'); if(!b) return;
  if(b.dataset.install) installId(b.dataset.install);
  else if(b.dataset.all) installAll(b.dataset.all);
  else if(b.dataset.copy) copyId(b.dataset.copy);
});
document.getElementById('plats').addEventListener('click',ev=>{
  const b=ev.target.closest('button[data-p]'); if(!b) return;
  plat=b.dataset.p;
  [...document.getElementById('plats').children].forEach(x=>x.classList.toggle('on',x===b));
  render();
});
document.getElementById('kinds').addEventListener('click',ev=>{
  const b=ev.target.closest('button[data-k]'); if(!b) return;
  kind=b.dataset.k;
  [...document.getElementById('kinds').children].forEach(x=>x.classList.toggle('on',x===b));
  render();
});
document.getElementById('fmts').addEventListener('click',ev=>{
  const b=ev.target.closest('button[data-f]'); if(!b) return;
  fmt=b.dataset.f;
  [...document.getElementById('fmts').children].forEach(x=>x.classList.toggle('on',x===b));
  render();
});
document.getElementById('sorts').addEventListener('click',ev=>{
  const b=ev.target.closest('button[data-s]'); if(!b) return;
  sortMode=b.dataset.s;
  [...document.getElementById('sorts').children].forEach(x=>x.classList.toggle('on',x===b));
  render();
});
let qT=null;
document.getElementById('q').addEventListener('input',ev=>{
  clearTimeout(qT);
  qT=setTimeout(()=>{q=(ev.target.value||'').trim().toLowerCase();render();},200);
});
document.getElementById('btnRefresh').onclick=async()=>{say('Actualizando…','busy');await loadCfg();await loadCat();await pollStatus();say('Listo.','ok');};
document.getElementById('btnPause').onclick=async()=>{
  try{
    const want=!pullPaused;
    const j=await api('/api/remote/pull-pause',{method:'POST',body:JSON.stringify({paused:want})});
    say(j.message||(want?'Copia pausada.':'Copia reanudada.'),'ok');
    pollStatus();
  }catch(e){say(String(e.message||e),'err');}
};
document.getElementById('btnCancel').onclick=async()=>{
  try{const j=await api('/api/remote/pull-cancel',{method:'POST',body:'{}'});say(j.message||'Copia cancelada.','ok');pollStatus();}
  catch(e){say(String(e.message||e),'err');}
};
(async function(){
  try{await loadCfg();await loadCat();await pollStatus();say(cfg.shared?'Listo.':'Activa compartir en el PC.','');}
  catch(e){say('No se pudo cargar: '+e.message,'err');list.innerHTML='<div class="empty">Error de red.</div>';}
  setInterval(pollStatus,4000);
})();
</script>
</body>
</html>
""";
}
