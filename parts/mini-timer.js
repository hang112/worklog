const miniClock = (() => {
  const left=t=>Math.max(0,t.status==='paused'?t.remaining:t.endAt-Date.now());
  const parts=ms=>{
    const s=Math.ceil(ms/1000);
    return [Math.floor(s/3600),Math.floor(s/60)%60,s%60].map(pad)
  };
  const active=()=>db.timers.filter(t=>t.status!=='finished').sort((a,b)=>
    (a.status==='paused')-(b.status==='paused')||(a.endAt||a.remaining)-(b.endAt||b.remaining)||Number(a.id.slice(1))-Number(b.id.slice(1)));
  const button=(action,symbol,label,id='')=>`<button type="button" class="icon-btn mt-${action}" title="${label}" aria-label="${label}" data-timer-id="${esc(id)}" onclick="miniClock.change('${action}',this.dataset.timerId,this)">${icon(symbol,15)}</button>`;
  const slot=$('mt-slot'),timerList=$('mt-list');
  const countdownText=t=>parts(left(t)).join(':').replace(/^00:/,'');
  let draft=null;
  const elapsed=t=>Math.max(0,1-left(t)/Math.max(1,t.duration));
  function dial(t,size){
    const target=new Date(t.endAt),h=target.getHours()*30+target.getMinutes()/2,m=target.getMinutes()*6;
    return `<svg class="mt-dial" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" aria-hidden="true">
      <circle cx="12" cy="12" r="10" opacity=".29"/>
      <circle data-dial="${t.id}" cx="12" cy="12" r="10" pathLength="100" stroke-dasharray="${elapsed(t)*100} 100" transform="rotate(-90 12 12)"/>
      <path d="M12 12V8" transform="rotate(${h} 12 12)"/><path d="M12 12V5.6" transform="rotate(${m} 12 12)"/>
      <circle cx="12" cy="12" r="1.3" fill="currentColor" stroke="none"/></svg>`
  }
  function badge(items){
    if(!slot.hidden)return `<button class="row clock-link showing" aria-label="收起计时器" aria-expanded="true" aria-controls="mt-slot" onclick="miniClock.collapse()">
      ${icon('timer',15)}${items.length}${icon('chevron-down',13)}</button>${button('new','plus','新建计时器')}`;
    const t=items[0];
    if(!t)return `<button class="clock-link row idle" onclick="openTimers($('timerBadge'))" aria-label="新建计时器">${icon('timer',15)}</button>`;
    const alarm=t.mode==='alarm',paused=t.status==='paused';
    const caption=alarm?dial(t,19)+`<span class="ellipsis">${esc(t.title)}</span>`:icon('timer',15)+`<time data-left-id="${t.id}">${countdownText(t)}</time>`;
    return `<div class="tiny-clock row ${t.status}"><button class="row clock-link" title="${esc(t.title)} · 全部计时器" aria-expanded="false" aria-controls="mt-slot" onclick="openTimers($('timerBadge'))">${caption}</button>
      ${alarm?'':paused?button('resume','play','继续',t.id):button('pause','pause','暂停',t.id)}</div>`
  }
  function list(items){
    return items.map(t=>{
      const alarm=t.mode==='alarm',paused=t.status==='paused';
      const when=alarm?`<time><small>${shortDate(t.endAt)}</small>${hourMin(t.endAt)}</time>`:`<time data-left-id="${t.id}">${countdownText(t)}</time>`;
      return `<div class="mt-item row ${t.status}">
        <button type="button" class="row grow" title="编辑 ${esc(t.title)}" onclick="miniClock.change('edit','${t.id}')">
          ${alarm?dial(t,18):icon('timer',18)}<span class="ellipsis grow">${esc(t.title)}</span>${when}
        </button>
        ${alarm?'':paused?button('resume','play','继续',t.id):button('pause','pause','暂停',t.id)}
        ${button('more','ellipsis','更多操作',t.id)}
      </div>`
    }).join('')||'<p class="muted">暂无计时器</p>'
  }
  function more(anchor,t){
    popup(anchor,`<div class="mt-options" data-id="${t.id}">${item('编辑','pencil',`miniClock.change('edit','${t.id}')`)}
      ${item('删除','trash-2',`miniClock.change('delete','${t.id}')`,'danger')}</div>`,102)
  }
  timerList.addEventListener('scroll',()=>{if(document.querySelector('#popover .mt-options'))closeMenu()});
  // Detach the editor while picking a sound. Restoring the same DOM keeps the draft intact.
  function panel(html){
    const previous=$('popover').querySelector('.mt-box');
    popup($('timerBadge'),html,284);
    const box=$('popover').firstElementChild;
    box.previous=previous;
    $('popover').scrollTop=0;
    return box
  }
  function back(){
    stopPreview();
    const previous=$('popover').firstElementChild?.previous;
    if(!previous)return closeMenu();
    $('popover').replaceChildren(previous);
    refreshCount();
    previous.refresh?.()
  }
  function refreshCount(){
    if($('mt-count'))$('mt-count').textContent=active().length
  }
  function renderTimers(){
    const items=active();
    if(!items.length&&!draft)slot.hidden=true;
    const menu=document.querySelector('#popover .mt-options');
    if(menu&&!items.some(t=>t.id===menu.dataset.id))closeMenu();
    $('mt-return').hidden=!draft;
    $('timerBadge').innerHTML=badge(items);
    const position=timerList.scrollTop;
    timerList.innerHTML=slot.hidden?'':list(items);
    timerList.scrollTop=position;
    refreshCount();
    syncScrollMark()
  }
  function manage(){
    // The editor's 全部 action opens exactly the same inline list as the footer.
    draft=document.querySelector('#popover .mt-form');
    closeMenu();
    slot.hidden=false;
    renderTimers()
  }
  function collapse(){
    if(slot.hidden)return false;
    slot.hidden=true;
    if(draft){
      $('popover').replaceChildren(draft);
      draft.refresh();
      draft=null
    }else if(document.querySelector('#popover .mt-options'))closeMenu();
    renderTimers();
    return true
  }
  function open(anchor,taskId){
    if(!taskId&&!slot.hidden)collapse();
    else if(!taskId&&active().length)manage();
    else editor(taskId)
  }
  // Keep the selected digit editable, even when the neighboring rows are in motion.
  function wheel(col,values,index,alarm,refresh){
    const max=index?59:alarm?23:99,wrap=alarm||index!==0;
    const limit=n=>wrap?(n%(max+1)+max+1)%(max+1):Math.max(0,Math.min(max,n));
    const unit=['时','分','秒'][index];
    col.innerHTML='<span class="mt-digit"></span>'.repeat(7)+`<input type="text" maxlength="2" inputmode="numeric" autocomplete="off" aria-label="${unit}" title="点选输入数字，滚动或拖动调整">${alarm?'':'<span class="mt-unit">'+unit+'</span>'}`;
    const input=col.querySelector('input'),digits=col.querySelectorAll('.mt-digit');
    let offset=0,frame=0,step=0,drag;
    function paint(){
      const pos=values[index]+offset,base=Math.round(pos),focused=document.activeElement===input;
      digits.forEach((span,i)=>{
        const n=base+i-3,dy=n-pos,t=Math.abs(dy),y=dy*34-3.1*dy*t;
        span.textContent=pad(limit(n));
        span.style.opacity=(!wrap&&(n<0||n>max))||focused&&t<.5?0:Math.max(0,1-.46*Math.min(t,1)-.23*Math.max(t-1,0));
        span.style.transform=`translateY(${y}px) scale(${Math.max(.48,1-.22*Math.min(t,1)-.12*Math.max(t-1,0))})`
      });
      if(!focused)input.value=pad(values[index])
    }
    function ease(){
      cancelAnimationFrame(frame);
      offset=Math.abs(offset)<.025||matchMedia('(prefers-reduced-motion:reduce)').matches?0:offset*.66;
      paint();if(offset)frame=requestAnimationFrame(ease)
    }
    function move(delta){
      input.blur();
      const old=values[index];values[index]=limit(old+delta);
      offset-=wrap?delta:values[index]-old;ease();refresh()
    }
    col.addEventListener('wheel',e=>{
      e.preventDefault();step+=e.deltaY*(e.deltaMode?28:1);
      if(Math.abs(step)>=24){move(Math.sign(step));step=0}
    },{passive:false});
    col.onpointerdown=e=>{
      if(e.button!==0)return;
      e.preventDefault();input.blur();cancelAnimationFrame(frame);offset=0;
      const rect=col.getBoundingClientRect();
      drag={y:e.clientY,zone:e.clientY-rect.top-rect.height/2};
      col.setPointerCapture(e.pointerId)
    };
    col.onpointermove=e=>{
      if(!drag||(!drag.moved&&Math.abs(e.clientY-drag.y)<4))return;
      drag.moved=true;offset+=(drag.y-e.clientY)/30;drag.y=e.clientY;
      const delta=Math.round(offset),old=values[index];
      values[index]=limit(old+delta);
      offset=!wrap&&values[index]!==old+delta?0:offset-delta;
      paint();refresh()
    };
    col.onpointerup=()=>{
      if(!drag)return;
      if(drag.moved)ease();
      else if(Math.abs(drag.zone)<17){input.focus();input.select()}
      else move(Math.round(drag.zone/30));
      drag=null
    };
    col.onpointercancel=()=>{drag=null;ease()};
    input.onfocus=()=>{input.select();paint()};
    input.oninput=()=>{
      input.value=input.value.replace(/\D/g,'');
      if(!input.value)return;
      if(+input.value>max){input.value=input.value[0];toast(unit+'请输入 00 至 '+max)}
      values[index]=+input.value;paint();refresh();
      if(input.value.length===2){
        const next=col.parentElement.querySelectorAll('input')[index+1];
        if(next)next.focus();else input.select()
      }
    };
    input.onblur=()=>{input.value=pad(values[index]);requestAnimationFrame(paint)};
    input.onkeydown=e=>{
      if(e.key==='ArrowUp'||e.key==='ArrowDown'){
        e.preventDefault();values[index]=limit(values[index]+(e.key==='ArrowUp'?1:-1));
        input.value=pad(values[index]);input.select();paint();refresh()
      }
      if(e.key==='Enter'||e.key==='Escape'){input.blur();e.preventDefault();e.stopPropagation()}
    };
    paint()
  }
  function editor(taskId='',timer=null){
    const initial=timer?.mode==='alarm'?timer.endAt:Date.now()+25*60000;
    let alarm=timer?.mode==='alarm',date=dayKey(initial);
    const at=hourMin(initial).split(':').map(Number);
    const length=parts(timer?.mode==='countdown'?timer.duration:1500000).map(Number);
    let selected=timer?timerTone(timer):null;
    const mode=()=>alarm?'alarm':'countdown';
    const tone=()=>selected??defaultTimerTone(mode());
    const duration=()=>length.reduce((s,n)=>s*60+n,0)*1000;
    const stamp=()=>date+'T'+at.map(pad).join(':');
    const ending=now=>alarm?Date.parse(stamp()):now+duration();
    const box=panel(`<form class="mt-box mt-form">
      <div class="mt-head row"><h2 class="grow">${timer?'编辑计时器':'定时器'}</h2>
        ${timer?'':`<button type="button" class="row mt-manage" onclick="miniClock.change('list')">${icon('list',15)}全部 <span id="mt-count">${active().length}</span></button>`}
        ${button('back','x','关闭')}</div>
      <div class="mt-tabs row"><button type="button">倒计时</button><button type="button">闹钟</button></div>
      <div class="mt-when between">
        <label class="row">${icon('calendar-days',14)}<span class="mt-day"></span>${icon('chevron-down',12)}
          <input type="date" aria-label="闹钟日期" id="mt-date" min="${dayKey()}" max="9999-12-31" value="${date}"></label>
        <span class="row">${icon('timer',14)}倒计时长</span>
        <span class="mt-estimate"></span>
      </div>
      <div class="mt-wheels"></div><div class="mt-preset row"></div>
      <div class="mt-fields">
        <label class="row">${icon('tag',14)}名称<input class="grow" id="mt-title" maxlength="120" value="${esc(timer?.title||'')}" autocomplete="off"></label>
        <label class="row">${icon('link-2',15)}关联任务<select id="mt-task" class="grow" aria-label="关联任务">
          ${options({'':'不关联',...Object.fromEntries(db.tasks.map(t=>[t.id,t.title]))},taskId)}</select>${icon('chevron-right',13)}</label>
        <button type="button" class="row" id="mt-tone">${icon('bell',14)}铃声<span class="grow"></span>${icon('chevron-right',13)}</button>
      </div>
      <button type="submit" id="mt-go"></button></form>`);
    const dateField=$('mt-date'),title=$('mt-title'),task=$('mt-task'),toneButton=$('mt-tone');
    const tabs=box.querySelectorAll('.mt-tabs button'),wheels=box.querySelector('.mt-wheels');
    const estimate=box.querySelector('.mt-estimate'),presets=box.querySelector('.mt-preset');
    const shortcuts=[10,300,900,1500];
    function refresh(){
      const now=Date.now(),end=ending(now),mins=Math.ceil((end-now)/60000);
      const valid=alarm?mins>0:duration()>0;
      if(alarm){
        const d=new Date(end);
        dateField.min=dayKey();
        box.querySelector('.mt-day').textContent=(date===dayKey()?'今天 · ':date===offsetDay(1)?'明天 · ':d.getFullYear()+' 年 ')+dayName(end);
        const h=Math.floor(mins/60),m=mins%60;
        estimate.textContent=!valid?'请选择未来时间':h>=24?Math.floor(h/24)+' 天 '+h%24+' 小时后':(h?h+' 小时':'')+(h&&m?' ':'')+(m?m+' 分':'')+'后'
      }else estimate.textContent=valid?shortDate(end)+' '+hourMin(end)+(length[2]?':'+pad(new Date(end).getSeconds()):'')+' 结束':'请选择时长';
      estimate.classList.toggle('mt-invalid',!valid);
      presets.querySelectorAll('button').forEach((b,i)=>b.setAttribute('aria-pressed',!alarm&&duration()===shortcuts[i]*1000));
      title.placeholder=getTask(task.value)?.title||'选填';
      toneButton.querySelector('span').textContent=timerTones[tone()]+(!db.config.sound?' · 已静音':'')
    }
    function redraw(){
      tabs.forEach((b,i)=>b.setAttribute('aria-pressed',!!i===alarm));
      dateField.disabled=!alarm;dateField.parentElement.hidden=!alarm;dateField.parentElement.nextElementSibling.hidden=alarm;
      const col='<div class="mt-wheel"></div>';
      wheels.classList.toggle('mt-duration',!alarm);
      wheels.innerHTML=col+(alarm?'<span class="mt-colon">:</span>':col)+col;
      wheels.querySelectorAll('.mt-wheel').forEach((c,i)=>wheel(c,alarm?at:length,i,alarm,refresh));
      const labels=alarm?['15 分钟后','1 小时后','明早 9 点']:['10 秒','5 分钟','15 分钟','25 分钟'];
      presets.innerHTML=labels.map(t=>`<button type="button">${t}</button>`).join('');
      presets.querySelectorAll('button').forEach((b,i)=>b.onclick=()=>{
        if(alarm){
          const next=i===2?new Date(offsetDay(1)+'T09:00'):new Date(Date.now()+(i?60:15)*60000);
          date=dateField.value=dayKey(next);at.splice(0,2,next.getHours(),next.getMinutes())
        }else length.splice(0,3,...parts(shortcuts[i]*1000).map(Number));
        redraw()
      });
      $('mt-go').textContent=timer?'保存修改':alarm?'添加闹钟':'开始倒计时';refresh()
    }
    box.refresh=refresh;
    tabs.forEach((b,i)=>b.onclick=()=>{alarm=!!i;redraw()});
    dateField.onchange=()=>{if(dateField.value&&dateField.validity.valid)date=dateField.value;else dateField.value=date;refresh()};
    task.onchange=refresh;
    toneButton.onclick=()=>pickTone(tone(),alarm||timer?.snoozedAlarm&&timer.duration===duration(),value=>selected=value);
    box.onsubmit=e=>{
      e.preventDefault();
      const now=Date.now(),endAt=ending(now);
      if(timer&&(!db.timers.includes(timer)||timer.status==='finished'))return toast('计时器已结束');
      const reset=!timer||timer.mode!==mode()||(alarm?dateInput(timer.endAt)!==stamp():timer.duration!==duration());
      if(reset&&(!Number.isFinite(endAt)||endAt<=now||alarm&&dateInput(endAt)!==stamp()))return toast(alarm?'请选择未来时间':'请设置倒计时时长');
      const t=timer||{id:newId('R'),createdAt:now};
      const link=getTask(task.value);
      Object.assign(t,{taskId:link?.id||'',title:title.value.trim()||link?.title||(alarm?'闹钟':'倒计时'),mode:mode(),tone:tone()});
      if(reset)Object.assign(t,{duration:endAt-now,remaining:endAt-now,endAt,status:'running',finishedAt:0,notice:false,snoozedAlarm:false});
      if(!timer)db.timers=[t,...db.timers.filter(t=>!t.demo)];
      else delete t.demo;
      if(db.config.sound&&t.tone!=='none')unlock();
      if(timer)back();else closeMenu();
      save()
    };
    redraw()
  }

  // One source at a time, including while the next clip is being decoded.
  // The insertion-ordered set lets an alarm rejoin at the back after a full pass.
  let context,current,enabled=db.config.sound;
  const buffers=new Map(),failed=new Set(),pending=new Set(),seen=new WeakMap();
  function unlock(){
    if(!window.AudioContext)return;
    if(!context){
      context=new AudioContext({sampleRate:44100});
      context.onstatechange=()=>syncSounds()
    }
    if(context.state==='suspended')context.resume().catch(()=>{})
  }
  function stopSound(){
    if(!current)return;
    const {source,button,tone}=current;
    current=null;
    if(source){source.onended=null;source.stop()}
    if(button){
      button.innerHTML=icon('circle-play',16);
      button.title='试听'+timerTones[tone];button.setAttribute('aria-label',button.title)
    }
  }
  function stopPreview(){
    if(current?.button){stopSound();syncSounds()}
  }
  function preview(tone,button,loop){
    if(current?.button===button)return stopPreview();
    if(current?.timer)return;
    unlock();
    if(!context)return toast('当前浏览器无法播放提醒音');
    stopSound();
    button.innerHTML=icon('circle-pause',16);button.title='停止试听'+timerTones[tone];
    button.setAttribute('aria-label',button.title);
    play({tone,button,loop})
  }
  function syncSounds(due=[]){
    if(enabled&&!db.config.sound)stopSound();
    enabled=db.config.sound;
    const alerts=db.timers.filter(t=>t.status==='finished'&&t.notice&&!t.demo);
    const valid=new Set(alerts.filter(t=>enabled&&timerTone(t)!=='none'&&!failed.has(timerTone(t))));
    for(const t of pending)if(!valid.has(t))pending.delete(t);
    if(current?.timer&&(!valid.has(current.timer)||timerTone(current.timer)!==current.tone))stopSound();
    for(const t of alerts.sort((a,b)=>a.finishedAt-b.finishedAt)){
      // Remember a muted notice too. Enabling audio shouldn't replay past notifications.
      if(valid.has(t)&&(due.includes(t)||isAlarmNotice(t)&&seen.get(t)!==timerTone(t)))pending.add(t);
      seen.set(t,timerTone(t))
    }
    if(current?.button&&(!current.button.isConnected||pending.size))stopSound();
    if(current){
      // A lone alarm loops seamlessly. Finish its current pass when another arrives.
      if(current.timer&&current.source)current.source.loop=isAlarmNotice(current.timer)&&!pending.size;
      return
    }
    if(!pending.size||context?.state!=='running')return;
    const timer=pending.values().next().value;
    pending.delete(timer);play({timer,tone:timerTone(timer)})
  }
  async function play(request){
    current=request;
    const {timer,tone}=request;
    try{
      if(!buffers.has(tone)){
        const bytes=Uint8Array.from(atob(TIMER_SOUNDS[tone]),c=>c.charCodeAt(0));
        buffers.set(tone,context.decodeAudioData(bytes.buffer))
      }
      const buffer=await buffers.get(tone);
      if(current!==request)return;
      const source=context.createBufferSource(),gain=context.createGain();
      source.buffer=buffer;gain.gain.value=.48;source.connect(gain).connect(context.destination);
      source.loop=timer?isAlarmNotice(timer)&&!pending.size:!!request.loop;
      source.onended=()=>{
        if(current!==request)return;
        request.source=null;stopSound();
        if(timer&&isAlarmNotice(timer))pending.add(timer);
        syncSounds()
      };
      source.start();request.source=source
    }catch{
      failed.add(tone);
      if(current!==request)return;
      stopSound();toast('当前浏览器无法播放提醒音');syncSounds()
    }
  }
  function allowAlerts(){
    if(context?.state!=='running'&&db.config.sound&&db.timers.some(t=>!t.demo&&(t.status==='running'||t.notice)))unlock()
  }
  for(const event of ['pointerdown','keydown'])document.addEventListener(event,allowAlerts);
  window.addEventListener('pagehide',stopSound);
  function pickTone(selected,loop,choose){
    const box=panel(`<section class="mt-box"><div class="mt-head row"><h2 class="grow">铃声</h2>${button('back','x','关闭')}</div>
      <label class="mt-master between">允许到期响铃<input type="checkbox" ${db.config.sound?'checked':''}></label>
      ${Object.entries(timerTones).map(([key,label])=>`<div class="mt-sound row">
        <button type="button" class="between grow" data-tone="${key}" aria-pressed="${key===selected}">${label}${key===selected?icon('check',15):''}</button>
        ${key!=='none'?`<button type="button" class="icon-btn" title="试听${label}" aria-label="试听${label}">${icon('circle-play',16)}</button>`:''}</div>`).join('')}</section>`);
    box.querySelector('input').onchange=e=>{
      db.config.sound=e.target.checked;
      if(db.config.sound)unlock();else stopPreview();
      syncSounds();persist()
    };
    box.querySelectorAll('[data-tone]').forEach(b=>{
      b.onclick=()=>{choose(b.dataset.tone);back()};
      const previewButton=b.nextElementSibling;
      if(previewButton)previewButton.onclick=()=>preview(b.dataset.tone,previewButton,loop)
    })
  }
  function change(action,id,anchor){
    if(action==='back')return back();
    if(action==='list')return manage();
    if(action==='new')return draft?collapse():editor();
    const t=db.timers.find(t=>t.id===id);
    if(!t)return;
    if(action==='more')return more(anchor,t);
    if(action==='edit')return editor(t.taskId,t);
    if(action==='delete')db.timers=db.timers.filter(t=>t.id!==id);
    if(action==='pause'&&t.mode==='countdown'&&t.status==='running'){
      if(!left(t))return tick();
      Object.assign(t,{remaining:left(t),endAt:0,status:'paused'})
    }
    if(action==='resume'&&t.status==='paused'){
      Object.assign(t,{status:'running',endAt:Date.now()+t.remaining});
      if(db.config.sound)unlock()
    }
    if(action==='dismiss')t.notice=false;
    if(action==='snooze'&&t.notice){
      t.notice=false;
      db.timers.unshift({...t,id:newId('R'),mode:'countdown',tone:timerTone(t),snoozedAlarm:isAlarmNotice(t),createdAt:Date.now(),endAt:Date.now()+300000,
        duration:300000,remaining:300000,status:'running',finishedAt:0});
      if(db.config.sound)unlock()
    }
    save()
  }
  function notifications(){
    const alerts=db.timers.filter(t=>t.status==='finished'&&t.notice&&!t.demo);
    let node=$('mt-alerts');
    if(!alerts.length){node?.remove();return}
    if(!node){
      node=document.createElement('div');
      node.id='mt-alerts';
      node.setAttribute('role','alert');
      $('widget').append(node)
    }
    const ids=alerts.map(t=>t.id).join(',');
    if(node.dataset.ids===ids)return;
    node.dataset.ids=ids;
    node.innerHTML=alerts.map(t=>`<div class="mt-alert row">${icon('bell',19)}
      <div class="grow"><small>${isAlarmNotice(t)?'闹钟':'倒计时结束'}</small><b>${esc(t.title)}</b></div>
      ${button('snooze','timer-reset','5 分钟后提醒',t.id)}${button('dismiss','x','关闭提醒',t.id)}</div>`).join('')
  }
  function save(due=[]){
    persist();renderFooter();notifications();syncSounds(due)
  }
  function tick(){
    const now=Date.now(),due=db.timers.filter(t=>t.status==='running'&&t.endAt<=now).sort((a,b)=>a.endAt-b.endAt);
    if(due.length){
      for(const t of due)Object.assign(t,{status:'finished',remaining:0,finishedAt:t.endAt,notice:true});
      db.timers=db.timers.filter(t=>!t.demo||t.status!=='finished');
      save(due)
    }else{notifications();syncSounds()}
    document.querySelectorAll('time[data-left-id]').forEach(el=>{
      const t=db.timers.find(t=>t.id===el.dataset.leftId);
      if(!t)return;
      const str=countdownText(t);
      if(el.textContent!==str)el.textContent=str
    });
    document.querySelectorAll('[data-dial]').forEach(el=>{
      const t=db.timers.find(t=>t.id===el.dataset.dial);
      if(t)el.setAttribute('stroke-dasharray',elapsed(t)*100+' 100')
    });
    document.querySelector('.mt-form')?.refresh()
  }
  function afterCommand(){
    allowAlerts();notifications();syncSounds()
  }
  return {open,tick,change,renderTimers,collapse,back,stopPreview,afterCommand}
})();
function openTimers(anchor,taskId=''){miniClock.open(anchor,taskId)}
function tickTimers(){miniClock.tick()}
