/* Oreo Afterfall 1.1.1 — API 1, resource-only */
(() => {
  'use strict';
  const root = document.documentElement;
  const sheet = document.querySelector('link[data-plugin="oreo-afterfall"]');
  if (!sheet || root.dataset.afLoaded) return;
  root.dataset.afLoaded = '1';
  const key = 'oreo.afterfall.enabled';
  const motion = matchMedia('(prefers-reduced-motion: reduce)');
  const menu = '.stage > .panel > button.mbtn';
  const preview = '.stage > .left > .viewport';
  let active = true, held = null, replay = null, timer = 0;
  try { active = localStorage.getItem(key) !== 'off'; } catch {}
  const media = new WeakMap();
  const icons = {
    '◆':'M5 22V3m0 1c6-5 8 5 15 0v10c-7 5-9-5-15 0',
    '⬡':'M16 21v-2a5 5 0 0 0-5-5H7a5 5 0 0 0-5 5v2M13 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0m4-3a4 4 0 0 1 0 7m1 4q4 1 4 6',
    '⚔':'M3 3l5 1 11 12-3 3L4 7zM14 20l6-6m-2 4 3 3M15 9l5-6 1 4-4 4M4 14l6 6m-4-2-3 3m2-5 4-4m-1 7 4-4',
    '⌗':'M8 2h8v6H8zM2 16h8v6H2zm12 0h8v6h-8zM12 8v4m-6 4v-4h12v4',
    '↻':'M3 5v6h6M4 10a9 9 0 1 1 1 7m7-11v6l4 2',
    '▤':'M4 20V10h3v10M11 20V3h3v17m4 0V7h3v13M2 21h20',
    '▦':'M2 5l7-3 6 3 7-3v17l-7 3-6-3-7 3ZM9 2v17m6-14v17',
    '◇':'M3 7l9-5 9 5v10l-9 5-9-5zM3 7l9 5 9-5m-9 5v10m-4-17 9 5',
    '⚙':'M10 2h4l.6 2.7 2.4 1.4 2.6-.8 2 3.4-2 2.1v2.5l2 2.1-2 3.3-2.6-.8-2.4 1.4L14 22h-4l-.6-2.7L7 17.9l-2.6.8-2-3.3 2-2.1v-2.5l-2-2.1 2-3.4 2.6.8 2.4-1.4zM15.5 12a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0',
    '✕':'M12 2v10m-5-7a9 9 0 1 0 10 0'
  };
  const scars = {0:[72,0,2.42],2:[57,95,2.96],3:[68,0,1.69],6:[70,85,2.3],8:[52,33,2.48]};
  function dress(btn, i) {
    const icon = btn.querySelector('.ic')?.textContent.trim();
    const num = btn.querySelector('.txt');
    if (num) num.dataset.afNum = String(i+1).padStart(2, '0');
    if (icons[icon] && btn.dataset.afIcon !== icon) {
      const svg = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="white" stroke-linejoin="round" stroke-linecap="round" stroke-width="1.85"><path d="'+icons[icon]+'"/></svg>';
      btn.dataset.afIcon = icon;
      btn.style.setProperty('--af-icon','url("data:image/svg+xml,'+encodeURIComponent(svg)+'")');
    }
    btn.style.setProperty('--slice', (i*37+7)%98+'%');
    if (scars[i]) {
      const [x,y,d] = scars[i];
      btn.style.setProperty('--scar','var(--af-hit)');
      btn.style.setProperty('--scar-x',x+'%');
      btn.style.setProperty('--scar-y',y+'%');
      btn.style.setProperty('--scar-d',d+'em');
    } else btn.style.removeProperty('--scar');
  }
  function decorate(stage) {
    const video = stage.querySelector(preview);
    if (video) {
      video.setAttribute('role','button');
      video.setAttribute('aria-label','展开或收起战地影像');
      video.setAttribute('aria-expanded',String(video.hasAttribute('data-open')));
      video.tabIndex = 0;
    }
    stage.querySelectorAll(menu).forEach((btn,i)=>{
      if (btn.querySelector('.txt')?.dataset.afNum!==String(i+1).padStart(2,'0')) dress(btn,i);
    });
    if (!motion.matches && !stage.querySelector('.af-air')) {
      const air = document.createElement('div');
      air.className='af-air';
      air.setAttribute('aria-hidden','true');
      for (let i=0; i<22; i++) {
        const speck = document.createElement('i');
        speck.style.cssText = 'left:'+Math.random()*61+'%;top:'+(50+Math.random()*50)+'%;animation-duration:'+(4+Math.random()*6)+'s;animation-delay:-'+(Math.random()*10)+'s';
        air.append(speck);
      }
      stage.append(air);
    }
  }
  // CnCNet 0.3 caches two distinct players for "button" and "buttonHover".
  // Ask the host to initialise each once without emitting its preview sound.
  // Keep its volume, pointer filtering, input handling and cache intact.
  const ui = window.cncnet;
  const sounds = {
    buttonHover: {file:'assets/lock.wav'},
    button: {file:'assets/steel-hit.wav'}
  };
  function bindPlayer(name) {
    const slot = sounds[name];
    if (slot.audio || !ui?.playUiSound || !active) return;
    const proto = HTMLAudioElement.prototype;
    const own = Object.getOwnPropertyDescriptor(proto,'play');
    // The host call is synchronous. Restore the implementation before yielding
    // to any other code, even if no sound is configured or the volume is zero.
    try {
      Object.defineProperty(proto,'play',{configurable:true,value:function(){
        slot.audio=this;
        slot.original=this.src;
        return Promise.resolve();
      }});
      ui.playUiSound(name);
    } catch {
      // A client without accessible UI players simply retains its own sounds.
    } finally {
      if(own) Object.defineProperty(proto,'play',own);
      else delete proto.play;
    }
    if (!slot.audio) return;
    slot.url=new URL(slot.file,sheet.href).href;
    slot.audio.addEventListener('error',()=>{
      if(slot.audio.src===slot.url) {
        slot.failed=true;
        slot.audio.src=slot.original;
      }
    });
  }
  function syncSound(name) {
    const slot=sounds[name];
    bindPlayer(name);
    if (!slot.audio) return;
    const url=active && !slot.failed ? slot.url : slot.original;
    if(slot.audio.src!==url) {
      slot.audio.pause();
      slot.audio.src=url;
      slot.audio.load();
    }
  }
  function cue(name){
    if (!sounds[name].audio) syncSound(name);
    if (sounds[name].audio) ui.playUiSound(name);
  }
  // With zero volume the host deliberately doesn't allocate a player.
  // Bind it on the first interaction after a volume change.
  window.addEventListener('pointerover', e=>{
    if (!active || (e.pointerType && e.pointerType!=='mouse')) return;
    const el=e.target.closest?.('button:enabled,a[href],'+preview);
    if (!el || (e.relatedTarget && el.contains(e.relatedTarget))) return;
    if (el.matches(preview)) cue('buttonHover');
    else if (!sounds.buttonHover.audio) syncSound('buttonHover');
  },true);
  function secondaryClick(target){
    const el=target.closest?.('button:enabled,a[href]');
    if (!el || target.closest('.icon-sel-btn,.icon-sel-item,select,.set-toggle,[role="switch"],[aria-disabled="true"],input[type="checkbox"],input[type="radio"]')) return;
    // These controls already request "button" in the native click handler.
    if (el.closest('.groom,.load-tab,.stats-tab,.pm-tab')) {
      if(!sounds.button.audio) syncSound('button');
    } else cue('button');
  }
  function setTheme(on, save) {
    active = on;
    syncSound('buttonHover');
    syncSound('button');
    if (save) try { localStorage.setItem(key,on?'on':'off'); } catch {}
    const other = document.getElementById('ext-theme');
    if (other) {
      if (!media.has(other)) media.set(other,other.media);
      other.media = on ? 'not all' : media.get(other);
    }
    sheet.media = on ? 'all' : 'not all';
    root.toggleAttribute('data-af',on);
    if (!on) {
      document.querySelector('.af-air')?.remove();
      for (const el of document.querySelectorAll(preview)) {
        for (const attr of ['role','aria-label','aria-expanded','tabindex','data-open']) el.removeAttribute(attr);
      }
    }
    refresh();
  }
  function refresh() {
    const stage = document.querySelector('main.stage');
    if (active && stage) decorate(stage);
    const row = document.querySelector('.set-row[data-setting="MultiPlayer:Theme"]');
    if (!row) return;
    let toggle = row.querySelector('.af-toggle');
    if (!toggle) {
      toggle = document.createElement('button');
      toggle.type='button';
      toggle.className='af-toggle';
      toggle.style.cssText='flex:none;padding:6px 10px;margin:5px 0;border:1px solid currentColor;color:var(--cyan);background:var(--surface-field);font:600 12px var(--font-cn);cursor:pointer;white-space:nowrap';
      toggle.title='即时切换主题插件，关闭后使用客户端所选主题';
      toggle.addEventListener('click',()=>setTheme(!active,true));
      (row.querySelector('.set-info')||row).append(toggle);
    }
    const label = '余烬之城 · '+(active?'已开启':'已关闭');
    if (toggle.textContent!==label) toggle.textContent=label;
    toggle.setAttribute('aria-pressed',String(active));
  }
  // Blazor replaces the route contents. Keep its controls and event handlers intact.
  let frame = 0;
  const watcher = new MutationObserver(records => {
    if (frame || !records.some(r=>r.type==='attributes'||[...r.addedNodes].some(n=>n.nodeType===1))) return;
    frame = requestAnimationFrame(()=>{frame=0;refresh()});
  });
  watcher.observe(document.body,{childList:true,subtree:true,attributes:true,attributeFilter:['data-setting']});
  // A saved native theme selection takes precedence over the overlay.
  let baseTheme = null;
  const signature = ()=>[root.dataset.theme,document.getElementById('ext-theme')?.getAttribute('href')].join('|');
  function hostChanged(){
    const next = signature();
    if (next===baseTheme) return;
    baseTheme=next;
    if (active) setTheme(false,true);
  }
  const headWatcher = new MutationObserver(hostChanged);
  function watchBase(){
    baseTheme=signature();
    headWatcher.observe(document.head,{childList:true,subtree:true,attributes:true,attributeFilter:['href']});
    headWatcher.observe(root,{attributes:true,attributeFilter:['data-theme']});
  }
  setTheme(active,false);
  watchBase();
  function impact(btn,x,y,reduced) {
    const fx = document.createElement('div');
    fx.className='af-impact';
    fx.setAttribute('aria-hidden','true');
    fx.style.left=x+'px'; fx.style.top=y+'px';
    document.body.append(fx);
    setTimeout(()=>fx.remove(),reduced?100:390);
    const layer = (cls,frames,duration,delay=0)=>{
      const el = document.createElement('div');
      el.className=cls; fx.append(el);
      el.animate(frames,{duration,delay,easing:'ease-out',fill:'both'});
    };
    layer('hole', [{opacity:1},{opacity:1,offset:.71},{opacity:0}],reduced?96:375);
    if (reduced) return;
    btn.animate([{transform:'scale(1)'},{transform:'scale(.966)',filter:'brightness(1.85)',offset:.16},{transform:'scale(1.012)',offset:.52},{transform:'scale(1)'}],{duration:185});
    layer('flame',[{transform:'scale(.32)',opacity:1},{transform:'scale(1.04)',opacity:1,offset:.26},{transform:'scale(1.18)',opacity:0}],144);
    layer('smoke',[{transform:'scale(.25)',opacity:.1},{transform:'translate(-5%,-17%) scale(.65)',opacity:.35,offset:.51},{transform:'translate(-13%,-48%)',opacity:0}],335,30);
    layer('embers',[{opacity:.95},{opacity:.7,offset:.44},{opacity:0}],224,25);
    const size = fx.clientWidth;
    for (let i=0;i<32;i++) {
      const p=document.createElement('i');
      const angle='rotate('+(i*11.25+Math.random()*10)+'deg) ';
      const travel=size*(.24+Math.random()*.82);
      const time=148+Math.random()*138;
      p.style.width=travel*(.12+Math.random()*.21)+'px';
      fx.append(p);
      p.animate([{transform:angle+'translateX(2px)',opacity:1},
        {transform:angle+'translateX('+travel*.72+'px) scaleX(.91)',opacity:1,offset:.43},
        {transform:'translateY(19px) '+angle+'translateX('+travel+'px) scaleX(.25)',opacity:0}],
        {duration:time,easing:'ease-out',fill:'both'});
    }
  }
  window.addEventListener('keydown',e=>{
    if (!active) return;
    if (e.target.closest?.(preview) && ['Enter',' '].includes(e.key)) {
      e.preventDefault();
      if(!e.repeat) e.target.closest(preview).click();
    }
    if(e.key==='Escape' && held) {
      clearTimeout(timer); held=null;
    }
  },true);
  window.addEventListener('click',e=>{
    if(!active || e.button!==0) return;
    const screen=e.target.closest?.(preview);
    if (screen) {
      cue('button');
      screen.setAttribute('aria-expanded',String(screen.toggleAttribute('data-open')));
      return;
    }
    const btn=e.target.closest?.(menu);
    if (!btn) return secondaryClick(e.target);
    if (replay===btn || btn.matches(':disabled,[aria-disabled="true"]')) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    if (held) return;
    held=btn;
    cue('button');
    const reduced=motion.matches;
    const box=btn.getBoundingClientRect();
    const here=location.href;
    timer=setTimeout(()=>{
      held=null;
      if(!btn.isConnected || here!==location.href || btn.matches(':disabled,[aria-disabled="true"]')) return;
      replay=btn;
      try { btn.click(); } finally { replay=null; }
    },reduced?65:252);
    impact(btn,e.detail?e.clientX:box.left+box.width*.72,e.detail?e.clientY:box.top+box.height*.5,reduced);
  },true);
})();
