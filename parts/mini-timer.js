const miniClock = (() => {
  const pad = n=>String(n).padStart(2,'0');
  const left = t=>Math.max(0,t.status==='paused' ? t.remaining : t.endAt-Date.now());
  function parts(ms) {
    const s=Math.ceil(ms/1000);
    return [Math.floor(s/3600),Math.floor(s/60)%60,s%60].map(pad);
  }
  const button=(action,symbol,label,id='')=>`<button type="button" class="icon-btn" title="${label}" aria-label="${label}" data-timer-id="${esc(id)}" onclick="miniClock.change('${action}',this.dataset.timerId)">${icon(symbol,15)}</button>`;
  function list() {
    return db.timers.filter(t=>t.status!=='finished').map(t=>`<div class="mt-item">
      <span title="${esc(t.title)}">${esc(t.title)}</span>
      <time data-left-id="${esc(t.id)}">${parts(left(t)).join(':')}</time>
      ${t.mode==='alarm' ? icon('bell',14) : t.status==='paused' ? button('resume','play','继续',t.id) : button('pause','pause','暂停',t.id)}
      ${button('delete','x','取消定时器',t.id)}
    </div>`).join('');
  }
  function open(anchor,taskId) {
    const name=db.tasks.find(t=>t.id===taskId)?.title;
    const at=new Date(Date.now()+26*60000);
    const stamp=`${at.getFullYear()}-${pad(at.getMonth()+1)}-${pad(at.getDate())}T${pad(at.getHours())}:${pad(at.getMinutes())}`;
    const body=`<form class="mt-box" id="mt-form" data-task="${esc(taskId)}" onsubmit="event.preventDefault();miniClock.start(this)">
      <div class="mt-tabs">
        <button type="button" aria-pressed="true" onclick="miniClock.mode(false)">倒计时</button>
        <button type="button" aria-pressed="false" onclick="miniClock.mode(true)">定时提醒</button>
        ${button('close','x','关闭')}
      </div>
      <div id="mt-count">
        <div class="mt-digits">${['时','分','秒'].map((s,i)=>`<input type="text" maxlength="2" inputmode="numeric" autocomplete="off" aria-label="${s}" title="${s}" value="${i===1?'25':'00'}" onfocus="this.select()" oninput="miniClock.digits(this,${i})" onblur="this.value=this.value.padStart(2,'0')">`).join(':')}</div>
        <div class="mt-preset">${[10,300,900,1500].map(s=>`<button type="button" onclick="miniClock.preset(${s})" aria-pressed="${s===1500}">${s<60?'10 秒':s/60+' 分钟'}</button>`).join('')}</div>
      </div>
      <input class="mt-field" id="mt-at" type="datetime-local" aria-label="提醒时间" value="${stamp}" hidden disabled required>
      <input class="mt-field" id="mt-title" aria-label="提醒内容" maxlength="120" placeholder="${esc(name||'提醒内容（可选）')}" autocomplete="off">
      <button type="submit" class="btn primary" id="mt-go">开始计时</button>
      <div id="mt-list">${list()}</div>
    </form>`;
    popup(anchor,body,Math.min(276,innerWidth-24));
  }
  function mode(alarm) {
    document.querySelectorAll('.mt-tabs button[aria-pressed]').forEach((b,i)=>b.setAttribute('aria-pressed',!!i===alarm));
    $('mt-count').hidden=alarm;
    $('mt-at').hidden=$('mt-at').disabled=!alarm;
    $('mt-go').textContent=alarm?'设置提醒':'开始计时';
  }
  const fields=()=>[...document.querySelectorAll('.mt-digits input')];
  const seconds=()=>fields().reduce((s,f)=>s*60+Number(f.value),0);
  function preset(s) {
    if(s) fields().forEach((f,i)=>f.value=parts(s*1000)[i]);
    const n=seconds();
    document.querySelectorAll('.mt-preset button').forEach((b,i)=>b.setAttribute('aria-pressed',[10,300,900,1500][i]===n));
  }
  function digits(el,i) {
    el.value=el.value.replace(/\D/g,'');
    if(i && +el.value>59) el.value='59';
    if(el.value.length===2) fields()[i+1]?.focus();
    preset();
  }
  function start(form) {
    const alarm=!$('mt-at').disabled, now=Date.now();
    const endAt=alarm ? Date.parse($('mt-at').value) : now+1000*seconds();
    if(!Number.isFinite(endAt)||endAt<=now) return toast(alarm?'请选择未来时间':'请设置倒计时时长');
    const task=db.tasks.find(t=>t.id===form.dataset.task);
    const title=$('mt-title').value.trim()||task?.title||(alarm?'定时提醒':'倒计时');
    const duration=endAt-now;
    const t={id:newId('R'),taskId:task?.id||'',title,mode:alarm?'alarm':'countdown',duration,endAt,remaining:duration,status:'running',createdAt:now,finishedAt:0,notice:false};
    db.timers=[t,...db.timers.filter(t=>!t.demo)];
    closeMenu();
    save();
  }
  function change(action,id) {
    if(action==='close') return closeMenu();
    const t=db.timers.find(t=>t.id===id);
    if(!t) return;
    if(action==='delete') db.timers=db.timers.filter(t=>t.id!==id);
    if(action==='pause') {
      if(!left(t)) return tick();
      Object.assign(t,{remaining:left(t),endAt:0,status:'paused'});
    }
    if(action==='resume') Object.assign(t,{status:'running',endAt:Date.now()+t.remaining});
    if(action==='dismiss') t.notice=false;
    save();
  }
  function notifications() {
    const alerts=db.timers.filter(t=>t.status==='finished'&&t.notice&&!t.demo);
    let node=$('mt-alerts');
    if(!alerts.length) { node?.remove(); return; }
    if(!node) {
      node=document.createElement('div');
      node.id='mt-alerts';
      node.setAttribute('role','alert');
      ($('widget')||document.body).append(node);
    }
    const ids=alerts.map(t=>t.id).join(',');
    if(node.dataset.ids===ids) return;
    node.dataset.ids=ids;
    node.innerHTML=alerts.map(t=>`<div class="mt-alert">${icon('bell',19)}
      <div><small>${t.mode==='alarm'?'定时提醒':'倒计时结束'}</small><b>${esc(t.title)}</b></div>
      ${button('dismiss','x','关闭提醒',t.id)}</div>`).join('');
  }
  function save() {
    persist(); renderFooter();
    if($('mt-list')) $('mt-list').innerHTML=list();
    notifications();
  }
  function tick() {
    const due=db.timers.filter(t=>t.status==='running' && t.endAt<=Date.now());
    if(due.length) {
      for(const t of due) Object.assign(t,{status:'finished',remaining:0,finishedAt:t.endAt,notice:true});
      db.timers=db.timers.filter(t=>!t.demo||t.status!=='finished');
      save();
    } else notifications();
    document.querySelectorAll('#mt-list time').forEach(el=>{
      const t=db.timers.find(t=>t.id===el.dataset.leftId);
      if(t) el.textContent=parts(left(t)).join(':');
    });
  }
  return {open,tick,mode,preset,digits,start,change};
})();
function openTimers(anchor,taskId=''){ miniClock.open(anchor,taskId); }
function tickTimers(){ miniClock.tick(); }
