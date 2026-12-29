// The timer's deadline is absolute; an inactive or sleeping window catches up on the next tick.
const TimerUI = (() => {
  const byId = id => db.timers.find(t => t.id === id);
  const task = id => db.tasks.find(t => t.id === id);
  const two = n => String(n).padStart(2, '0');
  const countdown = n => {
    const s = Math.ceil(Math.max(0, n) / 1000);
    return [Math.floor(s/3600), Math.floor(s/60)%60, s%60].map(two).join(':');
  };
  function stamp(at, seconds=false) {
    const d = new Date(at), now = new Date();
    const prefix = d.toDateString() === now.toDateString() ? '' : `${d.getMonth()+1}月${d.getDate()}日 `;
    return `${prefix}${two(d.getHours())}:${two(d.getMinutes())}${seconds ? ':' + two(d.getSeconds()) : ''}`;
  }
  function inputDate(at) {
    const d = new Date(at);
    return `${d.getFullYear()}-${two(d.getMonth()+1)}-${two(d.getDate())}T${two(d.getHours())}:${two(d.getMinutes())}`;
  }
  const future = minutes => inputDate(Math.ceil(Date.now()/60000 + minutes) * 60000);
  const left = t => Math.max(0, t.status === 'running' ? t.endAt - Date.now() : t.remaining);
  const active = t => t && ['running','paused'].includes(t.status);
  const preset = (mins=25) => ({mode:'countdown', duration:mins*60000, at:future(mins), taskId:'', title:''});
  let draft = null, selected = '', deleting = '', audio = null;
  function prefill(taskId='') {
    selected = deleting = '';
    draft = {...preset(), taskId};
  }
  function button(action, name, label, id='', text='') {
    return `<button type="button" class="wl-tm-${text ? 'text' : 'icon'}" data-tm="${action}" data-tid="${esc(id)}" aria-label="${label}" title="${label}">${icon(name,16)}${text}</button>`;
  }
  function dial(content) {
    return `<div class="wl-tm-dial">
      <svg class="wl-tm-face" viewBox="0 0 240 240" aria-hidden="true">
        <circle cx="120" cy="120" r="114" fill="#fffdfa" stroke="#f4ede6" stroke-width="5"/>
        <circle data-tm-arc transform="rotate(-90 120 120)" cx="120" cy="120" r="114" fill="none" stroke="#e66a36" stroke-width="5" pathLength="100" stroke-dasharray="100" stroke-linecap="round"/>
        ${Array.from({length:60}, (_,i)=>`<path transform="rotate(${i*6} 120 120)" d="M120 16v${i%5 ? 3 : 7}" stroke="${i%5 ? '#e3ded8':'#bdb4a9'}" stroke-width="${i%5 ? 1 : 1.5}"/>`).join('')}
      </svg>${content}
    </div>`;
  }
  function setup() {
    const alarm = draft.mode === 'alarm';
    const linked = task(draft.taskId);
    const target = new Date(draft.at).getTime();
    const clock = alarm ? `
      <div class="wl-tm-caption">将在以下时间提醒</div>
      <strong>${target ? draft.at.slice(11,16) : '--:--'}</strong>
      <div class="wl-tm-caption">${target ? draft.at.slice(0,10) : '请选择日期和时间'}</div>` :
      `<div class="wl-tm-caption">时　·　分　·　秒</div>
      <div class="wl-tm-digits">${countdown(draft.duration).split(':').map((s,i) =>
        `<input aria-label="${['小时','分钟','秒'][i]}" data-tm-digit="${i}" type="text" maxlength="2" inputmode="numeric" autocomplete="off" value="${s}">`).join('<b>:</b>')}</div>
      <div class="wl-tm-caption" data-tm-estimate></div>`;
    return `<form id="wl-tm-start">
      ${draft.edit ? `<div class="wl-tm-heading">编辑定时器 ${button('back','x','取消编辑',draft.edit,'取消编辑')}</div>` : ''}
      <div class="wl-tm-switch">
        <button type="button" data-tm="countdown" aria-pressed="${!alarm}">${icon('timer',16)}倒计时</button>
        <button type="button" data-tm="alarm" aria-pressed="${alarm}">${icon('alarm-clock',16)}定时提醒</button>
      </div>
      ${dial(clock)}
      ${alarm ? `<label class="wl-tm-field">提醒时间<input type="datetime-local" name="at" required value="${esc(draft.at)}"></label>
        <div class="wl-tm-presets">${['15 分钟后','1 小时后','明早 9:00'].map((name,i) => `<button type="button" data-tm="after" data-tid="${i}">${name}</button>`).join('')}</div>`
      : `<div class="wl-tm-presets">${[10,300,900,1500,2700].map(s =>
         `<button type="button" data-tm="preset" data-tid="${s}" aria-pressed="${s*1000===draft.duration}">${s<60 ? s+' 秒': s/60+' 分钟'}</button>`).join('')}</div>`}
      <label class="wl-tm-field">提醒内容<input name="title" maxlength="120" autocomplete="off" value="${esc(draft.title)}" placeholder="${linked ? esc(linked.title) : '例如，跟进设计稿反馈（可选）'}"></label>
      <label class="wl-tm-field">关联任务<select name="taskId"><option value="">不关联任务</option>
        ${db.tasks.filter(t => t.status!=='done' || t.id===draft.taskId).map(t =>
          `<option value="${esc(t.id)}" ${draft.taskId===t.id?'selected':''}>${esc(t.title)}</option>`).join('')}
      </select></label>
      <button class="wl-tm-primary" type="submit">${draft.edit ? icon('check',17)+'保存修改' : icon(alarm?'bell':'play',17)+(alarm?'设置提醒':'开始计时')}</button>
    </form>`;
  }
  function detail(t) {
    const alarm = t.mode==='alarm', paused = t.status==='paused';
    const summary = alarm ? '提醒时间' : paused ? '已暂停' : '剩余时间';
    return `<section class="wl-tm-detail">
      <div class="wl-tm-heading">${button('edit','pencil','编辑定时器',t.id,'编辑')}${button('new','plus','新建定时器','','新建')}</div>
      ${dial(`<div class="wl-tm-caption">${summary}</div><strong data-tm-left="${esc(t.id)}">${alarm ? inputDate(t.endAt).slice(11,16) : countdown(left(t))}</strong><div class="wl-tm-caption">${alarm ? inputDate(t.endAt).slice(0,10) : paused ? '等待继续' : stamp(t.endAt,true)+' 结束'}</div>`)}
      <h3>${esc(t.title)}</h3>
      ${task(t.taskId) ? `<p>${icon('list-checks',15)} ${esc(task(t.taskId).title)}</p>` : ''}
      ${alarm ? `<p>${icon('bell',15)} ${stamp(t.endAt)} 提醒</p>` : `<button class="wl-tm-primary" type="button" data-tm="toggle" data-tid="${esc(t.id)}">${icon(paused?'play':'pause',17)}${paused?'继续计时':'暂停计时'}</button>`}
      ${deleting==='detail' ? confirmRemoval(t) : `<button type="button" class="wl-tm-secondary" data-tm="remove-detail" data-tid="${esc(t.id)}">${alarm?'取消提醒':'取消计时'}</button>`}
    </section>`;
  }
  function confirmRemoval(t) {
    return `<div class="wl-tm-row wl-tm-ask"><span>确定移除「${esc(t.title)}」？</span>
      <button type="button" data-tm="cancel">保留</button><button type="button" data-tm="delete" data-tid="${esc(t.id)}">移除</button></div>`;
  }
  function row(t) {
    const id = esc(t.id), alarm = t.mode==='alarm', finished = !active(t), paused = t.status==='paused';
    const info = finished ? stamp(t.finishedAt) + ' 已结束' : paused ? '已暂停' : stamp(t.endAt,!alarm) + (alarm?' 提醒':' 结束');
    if (deleting===t.id) return confirmRemoval(t);
    return `<div class="wl-tm-row ${selected===t.id?'wl-tm-selected':''}">
      <div class="wl-tm-kind">${icon(alarm?'bell':'timer',18)}</div>
      <${finished?'div':`button type="button" data-tm="view" data-tid="${id}"`} class="wl-tm-item">
        <span title="${esc(t.title)}">${esc(t.title)}</span>
        <small>${info}${finished&&!alarm ? ' · '+countdown(t.duration) : ''}</small>
      </${finished?'div':'button'}>
      ${!finished ? `<strong data-tm-left="${id}">${alarm ? inputDate(t.endAt).slice(11,16) : countdown(left(t))}</strong>` : ''}
      <div class="wl-tm-controls">
        ${finished ? button('again','rotate-ccw',alarm?'再次设置':'重新计时',t.id) : alarm ? '' : button('toggle',paused?'play':'pause',paused?'继续计时':'暂停计时',t.id)}
        ${button('remove','x','移除定时器',t.id)}
      </div>
    </div>`;
  }
  function panel(list, history) {
    return `<section class="wl-tm-panel">
      <div class="wl-tm-heading"><h3>${history?'最近结束':'当前定时器'} <small>${list.length}</small></h3>
        ${history?icon('history',17):`<span>${icon('clock',14)}<time></time></span>`}</div>
      ${list.length ? `<div class="wl-tm-rows">${list.map(row).join('')}</div>` : `<div class="wl-tm-blank">
        ${icon(history?'history':'timer',26)}
        <span>${history?'暂无已结束的定时器':'暂无进行中的计时或提醒'}</span>
      </div>`}
    </section>`;
  }
  function html() {
    if (!draft) prefill();
    if (draft.edit && !active(byId(draft.edit))) draft.edit = '';
    const focus = byId(selected);
    const live = db.timers.filter(active).sort((a,b)=>(a.status==='paused')-(b.status==='paused') || a.endAt-b.endAt);
    const history = db.timers.filter(t=>t.status==='finished').sort((a,b)=>b.finishedAt-a.finishedAt);
    return `<div class="wl-tm"><div class="wl-tm-grid">
      <section class="wl-tm-panel wl-tm-setup">${active(focus) ? detail(focus) : setup()}</section>
      <div class="wl-tm-lists">${panel(live,false)}${panel(history,true)}</div>
    </div></div>`;
  }
  function clocks() {
    const node = document.querySelector('.wl-tm');
    if (!node) return;
    node.querySelector('time').textContent = stamp(Date.now(), true);
    const estimated = node.querySelector('[data-tm-estimate]');
    if (estimated) estimated.textContent = '预计 '+stamp(Date.now()+draft.duration, true)+' 结束';
    const arc = node.querySelector('[data-tm-arc]'), focus = byId(selected);
    if (active(focus)) arc.style.strokeDashoffset = String(100 - Math.min(100, left(focus) / Math.max(1,focus.duration) * 100));
    node.querySelectorAll('[data-tm-left]').forEach(el => {
      const t = byId(el.dataset.tmLeft);
      if (t && t.mode==='countdown') el.textContent = countdown(left(t));
    });
  }
  function draw(save=false) {
    if (save) { persist(); renderSidebar(); }
    const node = document.querySelector('.wl-tm');
    if (node) {
      const field = document.activeElement;
      const typing = field?.form?.id==='wl-tm-start' && field.tagName==='INPUT';
      const position = typing ? [field.selectionStart,field.selectionEnd] : null;
      node.outerHTML = html();
      clocks();
      // A different timer can expire while a new reminder is being typed.
      if (typing) {
        const form = document.getElementById('wl-tm-start');
        const next = field.name ? form?.elements.namedItem(field.name)
          : form?.querySelector('[data-tm-digit="'+field.dataset.tmDigit+'"]');
        next?.focus({preventScroll:true});
        if (next?.type==='text') next.setSelectionRange(...position);
      }
    }
    notices();
  }
  function create(title, taskId, mode, duration, endAt) {
    const t = {id:newId('R'), title, taskId, mode, duration, endAt, remaining:duration,
      createdAt:Date.now(), status:'running', finishedAt:0, notice:false};
    db.timers.unshift(t);
    selected = t.id;
    deleting = '';
    draw(true);
  }
  document.addEventListener('submit', ev=>{
    if (ev.target.id !== 'wl-tm-start') return;
    ev.preventDefault();
    const alarm = draft.mode === 'alarm', now = Date.now();
    const end = alarm ? new Date(draft.at).getTime() : now+draft.duration;
    if (!Number.isFinite(end) || end<=now) return toast(alarm ? '提醒时间须晚于现在' : '请设置大于零的时长');
    const item = task(draft.taskId);
    const title = draft.title.trim() || item?.title || (alarm ? '定时提醒' : '倒计时 '+countdown(draft.duration));
    const mode = draft.mode;
    if (draft.edit) {
      const t=byId(draft.edit);
      if (!active(t) || !left(t)) { tick(); return toast('此计时已结束'); }
      const changed = t.mode!==mode || (alarm ? inputDate(t.endAt)!==draft.at : t.duration!==draft.duration);
      if (changed) Object.assign(t, {mode, duration:end-now, remaining:end-now, endAt:end, status:'running'});
      Object.assign(t,{title, taskId:item?.id||''});
      prefill();
      selected=t.id;
      draw(true);
      return toast('定时器已更新');
    }
    prefill();
    create(title,item?.id||'',mode,end-now,end);
    toast(alarm ? '提醒已设置' : '倒计时已开始');
  });
  document.addEventListener('focusin',ev=>{ if (ev.target.matches?.('[data-tm-digit]')) ev.target.select(); });
  document.addEventListener('focusout',ev=>{ if (ev.target.matches?.('[data-tm-digit]')) ev.target.value = two(Number(ev.target.value)); });
  document.addEventListener('input',ev=>{
    const el = ev.target;
    if (el.form?.id !== 'wl-tm-start') return;
    if (el.hasAttribute('data-tm-digit')) {
      const parts = [...el.form.querySelectorAll('[data-tm-digit]')];
      const i = Number(el.dataset.tmDigit);
      el.value = el.value.replace(/\D/g,'');
      if (i && +el.value>59) el.value = '59';
      draft.duration = parts.reduce((n,p) => 60*n+Number(p.value), 0) * 1000;
      el.form.querySelectorAll('[data-tm="preset"]').forEach(b=>b.setAttribute('aria-pressed',Number(b.dataset.tid)*1000===draft.duration));
      if (el.value.length===2) parts[i+1]?.focus();
      clocks();
    } else if (['title','taskId','at'].includes(el.name)) {
      draft[el.name] = el.value;
      if (el.name==='taskId') el.form.elements.title.placeholder = task(el.value)?.title || '例如，跟进设计稿反馈（可选）';
      if (el.name==='at') {
        el.form.querySelector('.wl-tm-dial strong').textContent = el.value.slice(11,16) || '--:--';
        el.form.querySelector('.wl-tm-dial .wl-tm-caption:last-child').textContent = el.value.slice(0,10) || '请选择日期和时间';
      }
    }
  });
  document.addEventListener('click',ev=>{
    const b = ev.target.closest('[data-tm]');
    if (!b) return;
    const action = b.dataset.tm, id = b.dataset.tid, t = byId(id);
    deleting = '';
    if (action==='new') prefill();
    else if (action==='alarm' || action==='countdown') {
      draft.mode=action;
      if (action==='alarm' && !(new Date(draft.at)>new Date())) draft.at=future(25);
    }
    else if (action==='preset') draft.duration = +id*1000;
    else if (action==='after') {
      const tomorrow = new Date();
      tomorrow.setDate(tomorrow.getDate()+1);
      tomorrow.setHours(9,0,0,0);
      draft.at = id==='2' ? inputDate(tomorrow) : future(id==='0'?15:60);
    }
    else if (action==='cancel') deleting = '';
    else if (!t) return;
    else if (action==='view') { if (draft.edit) prefill(); selected = id; }
    else if (action==='remove') deleting = id;
    else if (action==='remove-detail') deleting = 'detail';
    else if (action==='edit') {
      prefill(t.taskId);
      Object.assign(draft,{edit:t.id, title:t.title, mode:t.mode});
      if (t.mode==='alarm') draft.at=inputDate(t.endAt);
      else draft.duration=t.duration;
    } else if (action==='back') { prefill(); selected=id; }
    else {
      if (action==='delete') {
        if (draft?.edit===id) prefill();
        db.timers = db.timers.filter(x=>x.id!==id);
        if (selected===id) selected='';
      } else if (action==='toggle' && active(t) && t.mode==='countdown') {
        if (t.status==='running') {
          if (left(t)<=0) return tick();
          Object.assign(t,{remaining:left(t),status:'paused',endAt:0});
        } else Object.assign(t,{status:'running',endAt:Date.now()+t.remaining});
      } else if (action==='again' && !active(t)) {
        t.notice=false;
        if (t.mode==='countdown') return create(t.title,t.taskId,t.mode,t.duration,Date.now()+t.duration);
        prefill(t.taskId);
        const tomorrow = new Date(), prior = new Date(t.endAt);
        tomorrow.setHours(prior.getHours(),prior.getMinutes(),0,0);
        if (+tomorrow<=Date.now()) tomorrow.setDate(tomorrow.getDate()+1);
        Object.assign(draft,{mode:'alarm',title:t.title,at:inputDate(tomorrow)});
      } else if (action==='dismiss') t.notice=false;
      else if (action==='snooze') {
        t.notice=false;
        return create(t.title,t.taskId,'countdown',300000,Date.now()+300000);
      } else return;
      return draw(true);
    }
    draw();
  });
  function notices() {
    const items = db.timers.filter(t=>t.status==='finished' && t.notice);
    let stack = document.getElementById('wl-tm-notices');
    if (!items.length) { stack?.remove(); return; }
    if (!stack) {
      stack = document.createElement('div');
      stack.id='wl-tm-notices';
      stack.setAttribute('aria-live','assertive');
      document.body.append(stack);
    }
    const key = JSON.stringify(items.map(t=>[t.id,t.title]));
    if (stack.dataset.key===key) return;
    stack.dataset.key=key;
    stack.innerHTML = items.map(t=>`<section class="wl-tm-notice">
      <div>${icon('bell',18)} ${t.mode==='alarm'?'定时提醒':'计时结束'} · ${stamp(t.finishedAt)}</div>
      <strong>${esc(t.title)}</strong>
      <footer>${button('snooze','clock','5 分钟后提醒',t.id,'5 分钟后提醒')}${button('dismiss','check','知道了',t.id,'知道了')}</footer>
    </section>`).join('');
  }
  // Web Audio needs a user gesture; the in-app reminder is independent of browser permissions.
  function unlock() {
    if (!db.config.sound || !window.AudioContext) return;
    try {
      audio ||= new AudioContext();
      if (audio.state==='suspended') audio.resume().catch(()=>{});
    } catch {}
  }
  document.addEventListener('pointerdown',unlock);
  document.addEventListener('keydown',unlock);
  function notify(t) {
    if (db.config.notify && window.Notification?.permission==='granted') {
      try { new Notification('Worklog · '+(t.mode==='alarm'?'定时提醒':'计时结束'),{body:t.title,tag:'worklog-'+t.id}); } catch {}
    }
    if (db.config.sound && audio?.state==='running') {
      const o=audio.createOscillator(), gain=audio.createGain(), now=audio.currentTime;
      o.frequency.value=800;
      gain.gain.setValueAtTime(.12,now);
      gain.gain.exponentialRampToValueAtTime(.0001,now+.38);
      o.connect(gain); gain.connect(audio.destination);
      o.start(); o.stop(now+.4);
    }
  }
  function tick() {
    const due = db.timers.filter(t=>t.status==='running' && t.endAt<=Date.now());
    if (due.length) {
      due.forEach(t=>Object.assign(t,{status:'finished',finishedAt:t.endAt,remaining:0,notice:true}));
      draw(true);
      due.forEach(notify);
    } else { clocks(); notices(); }
  }
  return {html, tick, prefill};
})();
function timersHTML() { return TimerUI.html(); }
function tickTimers() { TimerUI.tick(); }
function prefillTimer(taskId='') { TimerUI.prefill(taskId); }
