function modal(name,heading,body,footer='',cls='',submit=''){
 closeMenu();if(!overlayName)previousFocus=document.activeElement;
 overlayName=name;$('shade').hidden=false;
 $('overlay').innerHTML=`<${submit?'form':'section'} class="dialog ${cls}" role="dialog" aria-modal="true" aria-label="${esc(heading||'搜索')}" ${submit?`onsubmit="event.preventDefault();${submit}"`:''}>
 ${heading?`<div class="d-head"><h2>${esc(heading)}</h2><button type="button" class="icon-btn" title="关闭" onclick="closeModal()">${icon('x',19)}</button></div>`:''}
 <div class="${heading?'d-body':'search-body'}">${body}</div>
 ${footer?`<div class="d-foot">${footer}</div>`:''}</${submit?'form':'section'}>`;
 const el=$('overlay').querySelector('[autofocus]')||$('overlay').querySelector('input,button');
 el?.focus({preventScroll:true})
}
function closeModal(){if(!overlayName)return;overlayName='';$('overlay').replaceChildren();$('shade').hidden=true;previousFocus?.focus?.({preventScroll:true})}
function okButtons(title='保存'){return `<button type="button" class="btn" onclick="closeModal()">取消</button><button type="submit" class="btn primary">${title}</button>`}
function ask(heading,desc,action,label='删除'){
 confirmAction=action;
 modal('confirm',heading,`<p class="pre">${esc(desc)}</p>`,`<button class="btn" autofocus onclick="closeModal()">取消</button><button class="btn danger-fill" onclick="closeModal();confirmAction()">${label}</button>`)
}
function toast(message,label='',action=null){
 clearTimeout(toast.timer);toastAction=action;
 $('toasts').innerHTML=`<div class="toast row">${esc(message)}${label?`<button onclick="$('toasts').replaceChildren();toastAction()">${esc(label)}</button>`:''}</div>`;
 toast.timer=setTimeout(()=>$('toasts').replaceChildren(),label?5800:2800)
}
function changed(msg){closeMenu();closeModal();persist();render();if(msg)toast(msg)}
function closeMenu(){$('popover').replaceChildren()}
function popup(anchor,body,width=188){
 const pop=$('popover'),r=anchor.getBoundingClientRect();
 const frame=$('widget')?.getBoundingClientRect();
 pop.innerHTML=body;pop.style.width=width+'px';
 if(frame){
  const left=r.left-frame.left, top=r.top-frame.top;
  const x=left<frame.width/2?left:r.right-frame.left-pop.offsetWidth;
  const limit=frame.height-pop.offsetHeight-5;
  const y=top+r.height+4<=limit?top+r.height+4:Math.max(6,top-pop.offsetHeight-4);
  pop.style.left=Math.max(6,Math.min(x,frame.width-pop.offsetWidth-6))+'px';
  pop.style.top=Math.min(limit,y)+'px';
  return
 }
 pop.style.left=Math.max(6,Math.min(r.right-width,innerWidth-width-8))+'px';
 pop.style.top=Math.max(5,Math.min(r.bottom+5,innerHeight-pop.offsetHeight-8))+'px';
}
function item(label,symbol,cb,cls=''){
 return `<button class="menu-item ${cls}" onclick="closeMenu();${cb}">${icon(symbol,16)}${esc(label)}</button>`
}
function options(map,selected){return Object.entries(map).map(([k,v])=>`<option value="${esc(k)}" ${String(k)===String(selected)?'selected':''}>${esc(v)}</option>`).join('')}
function listOpts(arr,selected){return options(Object.fromEntries(arr.map(v=>[v,v])),selected)}
function downloadText(name,text,type='text/plain'){
 const url=URL.createObjectURL(new Blob([text],{type:type+';charset=utf-8'})),a=document.createElement('a');
 a.href=url;a.download=name;a.click();setTimeout(()=>URL.revokeObjectURL(url),2000)
}

function complete(id){saveTask({id,status:'done'});changed();toast('任务已完结','撤销',()=>getTask(id)&&reopen(id))}
function reopen(id){
 const t=getTask(id);saveTask({id,status:states.includes(t.prevStatus)?t.prevStatus:'doing',progress:t.prevProgress||0});changed('任务已重新打开')
}
function moveTask(id,status){
 if(!getTask(id)||getTask(id).status===status)return;
 saveTask({id,status});changed('已移至'+stateNames[status])
}
function removeTask(id){ask('删除任务？','将删除「'+getTask(id).title+'」。已有日志和提醒会保留，并解除关联。',()=>{deleteTask(id);changed('任务已删除')})}

const progressOrder=(a,b)=>b.createdAt-a.createdAt||Number(b.id.slice(1))-Number(a.id.slice(1));
function taskLogs(id){
 return db.logs.filter(l=>l.taskId===id&&l.kind==='manual').sort(progressOrder)
}
function progressEntry(log,compact=false){
 const stamp=compact?(dayKey(log.createdAt)===dayKey()?hourMin(log.createdAt):dayKey(log.createdAt).slice(5)):fullDate(log.createdAt);
 const action=log.completed?'撤销完成':'完成进展';
 return `<div class="progress-entry" data-progress-id="${log.id}">
 <div class="progress-label">
 <button type="button" class="${compact?'ellipsis':'pre'}" title="${esc(log.text)}" onclick="editProgress(this,event)">${esc(log.text)}</button><time>${stamp}</time>
 </div>
 <button type="button" class="progress-check" aria-pressed="${!!log.completed}" aria-label="${action} · ${esc(log.text)}"
 title="${action}" onclick="toggleProgress('${log.id}')">${icon('check',14)}</button>
 </div>`
}
function editProgress(button,event){
 const id=button.closest('.progress-entry').dataset.progressId;
 const log=db.logs.find(l=>l.id===id&&l.kind==='manual'&&l.taskId);
 if(!log)return;
 const caret=event.detail&&document.caretPositionFromPoint?.(event.clientX,event.clientY);
 const field=document.createElement('textarea');
 field.className='progress-editor';
 field.rows=1;
 field.setAttribute('aria-label','修改进展描述');
 field.value=log.text;
 const original=field.value;
 button.hidden=true;
 button.after(field);
 field.oncontextmenu=e=>e.stopPropagation();
 field.onkeydown=e=>{
  e.stopPropagation();
  if(e.isComposing||e.keyCode===229)return;
  if(e.key==='Escape'||(e.key==='Enter'&&!e.shiftKey)){
   e.preventDefault();
   if(e.key==='Escape')field.value=original;
   field.blur();
   button.focus({preventScroll:true})
  }
 };
 field.onblur=()=>{
  const text=field.value.trim();
  field.remove();
  button.hidden=false;
  if(!text||field.value===original||text===log.text)return;
  log.text=text;log.updatedAt=Date.now();
  persist();
  // Keep the pending click target and any open task draft intact.
  for(const row of document.querySelectorAll(`[data-progress-id="${id}"]`)){
   const label=row.querySelector('.progress-label button'),check=row.querySelector('.progress-check');
   label.textContent=label.title=text;
   check.setAttribute('aria-label',check.title+' · '+text)
  }
 };
 field.focus({preventScroll:true});
 const offset=caret?.offsetNode===button.firstChild?caret.offset:original.length;
 field.setSelectionRange(offset,offset)
}
function toggleProgress(id){
 const log=db.logs.find(l=>l.id===id&&l.kind==='manual'&&l.taskId);
 if(!log)return;
 log.completed=!log.completed;
 log.updatedAt=Date.now();
 persist();
 // Keep the same detail row, keyboard focus and unsaved task fields.
 const check=document.querySelector(`#progressEntries [data-progress-id="${id}"] .progress-check`);
 if(check){
  check.setAttribute('aria-pressed',String(log.completed));
  check.title=log.completed?'撤销完成':'完成进展';
  check.setAttribute('aria-label',check.title+' · '+log.text)
 }
 if(typeof renderRows==='function')renderRows();
 else render()
}
function taskProgress(id){
 const entries=taskLogs(id);
 return `<section class="task-progress">
 <div id="progressEntries"><strong>${entries.length?'任务进展':'暂无进展'}</strong>
 ${entries.map(l=>progressEntry(l)).join('')}</div>
 <textarea id="follow" aria-label="记进展" class="control" placeholder="写下进展，随任务一起保存"></textarea>
 </section>`
}
function taskForm(id='',status='todo',fromNote=''){
 const t=getTask(id),n=db.notes.find(a=>a.id===fromNote);
 const s=t?.status||status;
 const defDue=dateTab==='today'&&page==='board'?dayKey()+'T18:00':'';
 modal('task',t?'任务详情 · '+id:'新建任务',`<div class="fields">
 <label class="field">任务名称<input class="control" maxlength="160" id="taskTitle" required ${t?'':'autofocus'} placeholder="要完成什么？" value="${esc(t?.title||n?.title||n?.text?.split('\n')[0].slice(0,45)||'')}"></label>
 ${t?taskProgress(id):''}
 <label class="field">简要说明<textarea class="control" id="description" placeholder="补充背景、对接人或下一步行动…">${esc(t?.description??n?.text??'')}</textarea></label>
 <div class="fields two">
 <label class="field">状态<select class="control" id="status" onchange="syncProgress(true)">${options(stateNames,s)}</select></label>
 <label class="field">优先级<select class="control" id="priority">${listOpts(priorities,t?.priority||boardFilter.priority||db.config.priority)}</select></label>
 <label class="field">项目<input id="project" class="control" list="projects" placeholder="选择或输入项目" value="${esc(t?.project??boardFilter.project)}"><datalist id="projects">${listOpts(projects())}</datalist></label>
 <label class="field">截止时间<input type="datetime-local" min="0001-01-01T00:00" max="9999-12-31T23:59" class="control" id="due" value="${esc(t?.due??defDue)}"></label></div>
 <div class="field"><div class="between">完成进度<div class="row"><input id="progressNum" aria-label="进度百分比" class="control" style="width:70px;height:30px" type="number" min="0" max="100" value="${t?.progress||0}" oninput="syncProgress(false,this)">%</div></div>
 <input aria-label="进度" type="range" id="progress" value="${t?.progress||0}" min="0" max="100" oninput="syncProgress(false,this)"></div>
 </div>
 ${t?`<div class="divider"></div><button type="button" class="btn small" onclick="if(saveTaskForm('${id}',true))taskTimer('${id}')">${icon('alarm-clock',14)}保存并设提醒</button>`:''}`,
 `${t?`<button type="button" title="删除任务" class="icon-btn danger" onclick="removeTask('${id}')">${icon('trash-2',17)}</button>
 <button type="button" class="btn plain" onclick="${s==='done'?`reopen('${id}')`:`$('status').value='done';syncProgress(true);$('taskTitle').form.requestSubmit()`}">${icon(s==='done'?'archive-restore':'circle-check',16)}${s==='done'?'重新打开':'完结'}</button><div class="grow"></div>`:''}${okButtons(t?'保存':'创建任务')}`,t?'drawer':'wide',`saveTaskForm('${id}')`);
 $('progress').dataset.prev=t?.prevProgress||0
}
function syncProgress(fromStatus,src){
 const p=$('progress'),n=$('progressNum'),s=$('status');
 if(fromStatus){
  if(s.value==='done'){if(+p.value<100)p.dataset.prev=p.value;p.value=100}
  else if(+p.value===100)p.value=p.dataset.prev||0;
  n.value=p.value
 }else{
  if(src===n&&n.value==='')return;
  p.value=src.value;n.value=p.value;
  if(+p.value===100)s.value='done';else if(s.value==='done')s.value='doing'
 }
}
function saveTaskForm(id,quiet=false){
 const title=$('taskTitle').value.trim();
 if(!$('taskTitle').form.reportValidity()||!title){toast('请检查任务名称和日期');return false}
 const t=saveTask({...(id?{id}:{}),title,description:$('description').value.trim(),priority:$('priority').value,project:$('project').value.trim(),due:$('due').value,status:$('status').value,progress:+$('progress').value});
 if($('follow')?.value.trim())addLog($('follow').value.trim(),t.id);
 if(!id&&page==='board'){dateTab='all';boardFilter={priority:'',project:''}}
 if(quiet){persist();return true}
 changed();if(t.status==='done')toast('已保存到已完结','重新打开',()=>getTask(t.id)&&reopen(t.id));else toast(id?'任务已保存':'任务已创建');
 return true
}

function logForm(id='',taskId=''){
 const l=db.logs.find(v=>v.id===id);
 if(l?.kind==='auto'){modal('view-log','任务动态',`<small class="muted">${fullDate(l.createdAt)}</small><p class="pre">${esc(l.text)}</p>`,l.taskId?`<button class="btn" onclick="taskForm('${l.taskId}')">查看关联任务</button>`:'');return}
 modal('log',l?'编辑日志':taskId?'记进展':'记工作日志',`<div class="fields">
 <label class="field">记录内容<textarea required autofocus class="control" id="logText" style="height:160px" placeholder="记录今天的进展或下一步行动…">${esc(l?.text)}</textarea></label>
 <label class="field">关联任务<select id="logLink" class="control"><option value="">不关联任务</option>${options(Object.fromEntries(db.tasks.map(t=>[t.id,t.id+' · '+t.title])),l?.taskId??taskId)}</select></label>
 <label class="field">记录时间<input required class="control" type="datetime-local" id="logTime" value="${dateInput(l?.createdAt||Date.now())}"></label></div>`,okButtons(),' ',`saveLog('${id}')`)
}
function saveLog(id){
 const l=db.logs.find(t=>t.id===id),text=$('logText').value.trim(),taskId=$('logLink').value,rawTime=$('logTime').value,createdAt=l&&dateInput(l.createdAt)===rawTime?l.createdAt:rawTime===dateInput(Date.now())?Date.now():Date.parse(rawTime);
 if(!text)return toast('请填写记录内容');
 if(!Number.isFinite(createdAt)||createdAt<0)return toast('请选择有效时间');
 if(l)Object.assign(l,{taskId,text,createdAt,completed:!!taskId&&l.completed,updatedAt:Date.now()});else addLog(text,taskId,'manual',createdAt);
 logKind='all';if(!visibleLogs().some(a=>a.createdAt===createdAt)){logRange='date';logDate=dayKey(createdAt)}
 changed(taskId?'进展已保存':'日志已保存')
}
function removeLog(id){ask('删除这条日志？','关联任务不受影响。',()=>{db.logs=db.logs.filter(l=>l.id!==id);changed('日志已删除')})}

function noteForm(id=''){
 const n=db.notes.find(t=>t.id===id);
 modal('note',n?'编辑便签':'新建便签',`<div class="fields"><input aria-label="便签标题" autofocus class="control" id="noteTitle" placeholder="标题（选填）" value="${esc(n?.title)}">
 <textarea aria-label="便签正文" class="control" id="noteText" placeholder="随手记点什么…" style="height:220px">${esc(n?.text)}</textarea>
 <div class="row wrap">${Object.entries(noteColors).map(([k,name])=>`<label class="swatch ${k}" title="${name}"><input type="radio" name="color" aria-label="${name}" value="${k}" ${k===(n?.color||'yellow')?'checked':''}>${icon('check',15)}</label>`).join('')}<div class="grow"></div><label class="row"><input type="checkbox" id="pinned" ${n?.pinned?'checked':''}>置顶</label></div></div>`,
 `${n?`<button class="btn plain" type="button" onclick="saveNote('${id}',true)">${icon('list-todo',16)}转为任务</button><div class="grow"></div>`:''}${okButtons()}`,'',`saveNote('${id}')`)
}
function saveNote(id,convert=false){
 const data={title:$('noteTitle').value.trim(),text:$('noteText').value.trim(),color:document.querySelector('input[name=color]:checked').value,pinned:$('pinned').checked,updatedAt:Date.now()};
 if(!data.title&&!data.text)return toast('请填写标题或便签正文');
 if(!id)db.notes.unshift({...data,id:newId('N'),createdAt:Date.now()});else Object.assign(db.notes.find(n=>n.id===id),data);
 pinnedOnly=false;changed(convert?'':'便签已保存');if(convert)taskForm('','todo',id)
}
function pinNote(id){const n=db.notes.find(n=>n.id===id);n.pinned=!n.pinned;changed(n.pinned?'已置顶':'已取消置顶')}
function removeNote(id){ask('删除这条便签？','删除后无法恢复。',()=>{db.notes=db.notes.filter(n=>n.id!==id);changed('便签已删除')})}
