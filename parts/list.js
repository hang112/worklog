let overlayName='',previousFocus=null,confirmAction=null,toastAction=null;
let page='board',dateTab='all',boardFilter={priority:'',project:''},pinnedOnly=false,logRange='all',logKind='all',logDate=dayKey();
let order='priority',direction=1,query='',searchOpen=false;
const getTask=id=>db.tasks.find(t=>t.id===id);
const projects=()=>[...new Set(db.tasks.map(t=>t.project).filter(Boolean))];
const visibleLogs=()=>db.logs.slice().sort((a,b)=>b.createdAt-a.createdAt);
const taskLogs=id=>visibleLogs().filter(l=>l.taskId===id);
const isLate=t=>t.status!=='done'&&t.due&&Date.parse(t.due)<Date.now();
const viewNames={all:'当前任务',today:'今日截止',late:'已逾期',...stateNames};
function matchesView(t,view){
 if(view==='done')return t.status==='done';
 if(t.status==='done')return false;
 if(view==='all')return true;
 if(view==='today')return t.due.slice(0,10)===dayKey();
 return view==='late'?isLate(t):t.status===view
}
function currentList(){
 const result=db.tasks.filter(t=>matchesView(t,dateTab)&&(!query||[t.title,t.description,t.project,t.id].join(' ').toLowerCase().includes(query.toLowerCase())));
 const compare={title:(a,b)=>a.title.localeCompare(b.title,'zh-CN'),priority:(a,b)=>a.priority.localeCompare(b.priority),status:(a,b)=>states.indexOf(a.status)-states.indexOf(b.status),progress:(a,b)=>a.progress-b.progress,due:(a,b)=>(a.due||'~').localeCompare(b.due||'~'),completedAt:(a,b)=>a.completedAt-b.completedAt};
 return result.sort((a,b)=> {
   if(order==='due'&&(!a.due||!b.due))return Number(!a.due)-Number(!b.due);
   return direction*compare[order](a,b)||((a.due||'9999')<(b.due||'9999')?-1:a.due===b.due?0:1)
 })
}
function smallBtn(name,title,action){return `<button type="button" class="icon-btn" title="${title}" aria-label="${title}" onclick="${action}">${icon(name,17)}</button>`}
function render(){
 $('bar').innerHTML=`<svg class="mark" viewBox="0 0 32 32" aria-label="Worklog"><rect width="32" height="32" rx="9" fill="#e7622f"/><path d="m6.6 10.5 4.7 11.2L16 10.9l4.8 10.8 4.6-11.2" fill="none" stroke="white" stroke-width="3.2" stroke-linecap="round" stroke-linejoin="round"/></svg>
 <button class="view row" title="查看其他任务" onclick="viewMenu(this)">${viewNames[dateTab]} <b id="total"></b>${icon('chevron-down',16)}</button>
 <div class="grow"></div>
 ${searchOpen?`<div class="row find">${icon('search',16)}<input autofocus aria-label="搜索任务" id="find" placeholder="搜索任务" value="${esc(query)}" oninput="query=this.value.trim();renderRows()">${smallBtn('x','关闭搜索','toggleSearch()')}</div>`:smallBtn('search','搜索任务 · Ctrl K','toggleSearch()')}
 ${smallBtn('sticky-note','便签 · B','notesPopup(this)')}
 ${smallBtn('notebook-text','工作日志 · L','logsPopup(this)')}
 ${smallBtn('ellipsis','更多','moreTools(this)')}
 <i class="sep"></i><button class="btn primary create" onclick="newTask()" title="新建任务 · N">${icon('plus',17)}<span>新建</span></button>`;
 renderRows();renderFooter()
}
function toggleSearch(){searchOpen=!searchOpen;query='';render();$('find')?.focus()}
function newTask(){
 if(searchOpen)toggleSearch();
 popup(document.querySelector('.create'),`<form class="quick row" onsubmit="event.preventDefault();quickAdd()">
 <input id="quickName" class="control grow" maxlength="160" required autocomplete="off" placeholder="任务名称" aria-label="任务名称">
 ${smallBtn('sliders-horizontal','详细设置','quickMore()')}
 <button class="btn primary" aria-label="创建">${icon('corner-down-left',15)}</button></form>`,284);
 $('quickName').focus()
}
function quickMore(){
 const title=$('quickName').value;
 taskForm('',states.includes(dateTab)?dateTab:'todo');$('taskTitle').value=title
}
function quickAdd(){
 const title=$('quickName').value.trim();if(!title)return;
 const t=saveTask({title,status:states.includes(dateTab)?dateTab:'todo',due:dateTab==='today'?dayKey()+'T18:00':''});
 if(!matchesView(t,dateTab))dateTab='all';
 changed();
 document.querySelector('[data-id="'+t.id+'"]')?.scrollIntoView({block:'nearest'})
}
function orderMenu(anchor){
 const labels={priority:'优先级',due:'截止时间',progress:'进度',status:'状态',title:'任务名称'};
 popup(anchor,Object.entries(labels).map(([k,label])=>item(label,k===order?(direction===1?'arrow-up':'arrow-down'):'arrow-up-down',`sortByColumn('${k}')`,order===k?'active':'')).join(''),154)
}
function viewMenu(anchor){
 popup(anchor,Object.entries(viewNames).map(([key,title])=>(['todo','done'].includes(key)?'<hr>':'')+`<button class="menu-item ${key===dateTab?'active':''}" onclick="setView('${key}')">${icon(stateIcons[key]||({all:'list-todo',today:'calendar-days',late:'clock'})[key],15)}${title}<span class="grow"></span><small>${db.tasks.filter(t=>matchesView(t,key)).length}</small></button>`).join(''))
}
function setView(key){
 dateTab=key;query='';searchOpen=false;order=key==='done'?'completedAt':'priority';direction=key==='done'?-1:1;
 closeMenu();render();$('main').scrollTop=0
}
function sortByColumn(key){direction=key===order?-direction:1;order=key;renderRows()}
function renderRows(){
 const tasks=currentList();$('total').textContent=tasks.length;
 const active=db.tasks.filter(t=>t.status!=='done').length;
 $('widget').style.setProperty('--rows',Math.min(15,Math.max(10,active)));



 $('rows').innerHTML=tasks.map(listRow).join('')+(tasks.length?'':`<div class="empty">${icon('circle-check',26)}${query?'没有匹配的任务':'暂无任务'}</div>`)
 syncScrollMark()
}
function syncScrollMark(){
 const main=$('main'),mark=$('scrollMark'),ratio=main.clientHeight/main.scrollHeight;
 mark.hidden=ratio>=1;
 if(!mark.hidden){
  const scale=(main.clientHeight-10)/main.scrollHeight;
  mark.style.height=main.clientHeight*scale+'px';
  mark.style.transform=`translateY(${main.scrollTop*scale}px)`
 }
}
function listRow(t){
 const done=t.status==='done',id=t.id;
 const at=done?t.completedAt:t.due;
 const date=!at?'—':dayKey(at)===dayKey()?hourMin(at):dayKey(at)===offsetDay(1)?'明天':dayKey(at)===offsetDay(-1)?'昨天':dayKey(at).slice(5,7)+'/'+dayKey(at).slice(8,10);
 return `<div class="gridline taskrow ${t.status}" data-id="${id}" oncontextmenu="event.preventDefault();rowMenu(this,'${id}')" ondblclick="if(event.target===this)taskForm('${id}')">
 <div class="lead row"><button class="round" title="${stateNames[t.status]} · ${done?'重新打开':'完结'}" aria-label="${done?'重新打开':'完结'} ${esc(t.title)}" onclick="${done?'reopen':'complete'}('${id}')">${icon(stateIcons[t.status],15)}${icon(done?'undo-2':'check',13)}</button>
 <button class="task-link ellipsis" title="${esc([t.title,t.description].filter(Boolean).join(' · '))}" onclick="taskForm('${id}')">${esc(t.title)}</button></div>
 <button class="level ${t.priority}" aria-label="调整优先级 ${t.priority}" onclick="pick(this,'${id}','priority')">${t.priority}</button>

 <button class="pace row" title="${stateNames[t.status]} · 调整进度" aria-label="调整进度 ${t.progress}%" onclick="adjust(this,'${id}')"><i><b style="width:${t.progress}%"></b></i><span>${t.progress}%</span></button>
 <button class="when ${isLate(t)?'overdue':!done&&t.due.startsWith(dayKey())?'today':''}" title="${done?fullDate(t.completedAt):t.due?fullDate(t.due):'设置截止时间'}" onclick="${done?`taskForm('${id}')`:`deadline(this,'${id}')`}">${date}</button>
 ${smallBtn('ellipsis','任务操作',`rowMenu(this,'${id}')`)}
 </div>`
}
function pick(anchor,id,key){
 const labels=key==='priority'?Object.fromEntries(priorities.map(p=>[p,p])):stateNames;
 popup(anchor,Object.entries(labels).map(([k,label])=>`<button class="menu-item ${getTask(id)[key]===k?'active':''}" onclick="patchTask('${id}','${key}','${k}')">${key==='priority'?`<span class="level ${k}">${label}</span>`:icon(stateIcons[k],15)+label}<span class="grow"></span>${getTask(id)[key]===k?icon('check',14):''}</button>`).join(''),134)
}
function patchTask(id,key,value){
 if(key==='status'&&value==='done'||key==='progress'&&value===100)return complete(id);
 if(getTask(id).status==='done'&&key==='progress')saveTask({id,progress:value,status:getTask(id).prevStatus});
 else saveTask({id,[key]:value});
 changed()
}
function adjust(anchor,id){
 const n=getTask(id).progress;
 popup(anchor,`<div class="patch"><div class="between"><span>进度</span><b id="percent">${n}%</b></div>
 <input type="range" min="0" max="100" aria-label="修改进度" value="${n}" oninput="$('percent').textContent=this.value+'%'" onchange="patchTask('${id}','progress',+this.value)">
 <div class="between">${[0,25,50,75,100].map(v=>`<button onclick="patchTask('${id}','progress',${v})">${v}%</button>`).join('')}</div></div>`,239)
}
function deadline(anchor,id){
 const val=getTask(id).due||dayKey()+'T18:00';
 popup(anchor,`<form class="patch" onsubmit="event.preventDefault();patchTask('${id}','due',$('newDue').value)"><input class="control" id="newDue" type="datetime-local" min="0001-01-01T00:00" max="9999-12-31T23:59" aria-label="截止时间" value="${val}">
 <div class="between">${[0,1].map(n=>`<button type="button" onclick="$('newDue').value='${offsetDay(n)}T'+($('newDue').value.slice(11)||'18:00')">${n?'明天':'今天'}</button>`).join('')}<button type="button" onclick="patchTask('${id}','due','')">清除</button><button class="btn small primary">保存</button></div></form>`,260)
}
function rowMenu(anchor,id){
 popup(anchor,item('状态','circle-dot',`pick(document.querySelector('[data-id=${id}] .round'),'${id}','status')`)+item('编辑','pencil',`taskForm('${id}')`)+item('记进展','notebook-pen',`logForm('','${id}')`)+item('设提醒','timer',`taskTimer('${id}')`)+'<hr>'+item('删除','trash-2',`removeTask('${id}')`,'danger'),148)
}
function taskTimer(id){closeModal();render();openTimers($('timerBadge'),id)}
function notesPopup(a){
 const notes=db.notes.slice().sort((x,y)=>y.pinned-x.pinned||y.updatedAt-x.updatedAt);
 popup(a,`<div class="between pop-title">便签 ${smallBtn('plus','新建便签','noteForm()')}</div><div class="mini-items">${notes.map(n=>`<div class="row mini-item"><i class="chip ${n.color}"></i><button class="grow ellipsis" title="${esc(n.text)}" onclick="noteForm('${n.id}')">${esc(n.title||n.text)}</button>${smallBtn(n.pinned?'pin-off':'pin',n.pinned?'取消置顶':'置顶',`pinNote('${n.id}');notesPopup(document.querySelector('[title^=便签]'))`)}${smallBtn('trash-2','删除',`removeNote('${n.id}')`)}</div>`).join('')||item('添加便签','plus','noteForm()')}</div>`,318)
}
function logsPopup(a){
 let last='';
 const logs=visibleLogs().map(l=>{
   const day=dayKey(l.createdAt),title=last!==day?`<div class="log-date">${shortDate(l.createdAt)}</div>`:'';
   last=day;
   return title+`<div class="row mini-item"><small class="muted">${hourMin(l.createdAt)}</small><button class="grow ellipsis" title="${esc(l.text)}" onclick="logForm('${l.id}')">${esc([getTask(l.taskId)?.title,l.text].filter(Boolean).join(' · '))}</button>${smallBtn('trash-2','删除日志',`removeLog('${l.id}')`)}</div>`
 }).join('');
 popup(a,`<div class="between pop-title">工作日志 ${smallBtn('plus','记日志','logForm()')}</div><div class="mini-items">${logs||item('记日志','plus','logForm()')}</div>`,355)
}
function moreTools(a){
 popup(a,item('排序','arrow-up-down',`orderMenu(document.querySelector('[title=更多]'))`)+item('已完结','circle-check',`setView('done')`)+item('CLI 模拟器','square-terminal','miniCLI()')+item('导出备份','download','backup()')+item('导入备份','upload',`$('restore').click()`)+'<hr>'+item('快捷键','keyboard','keysHelp()'))
}
function miniCLI(){
 modal('cli','CLI 模拟器',`<pre class="pre" id="answer">worklog --help</pre><form class="row" onsubmit="event.preventDefault();executeLine()"><input class="control" id="cmd" aria-label="输入命令" autofocus value="worklog task list --json"><button class="btn primary">执行</button></form>`,'','wide')
}
function executeLine(){
 const response=simulateCLI($('cmd').value.trim());
 $('answer').textContent=JSON.stringify(response,null,2);
 if(db.timers.some(t=>!t.demo&&t.status==='running'))db.timers=db.timers.filter(t=>!t.demo);
 persist();render();$('cmd').select()
}
function backup(){
 const {accounts,...data}=db;
 data.timers=data.timers.filter(t=>!t.demo);
 downloadText('Worklog-'+dayKey()+'.json',JSON.stringify(data,null,2),'application/json')
}
async function restoreFile(f){
 const file=f.files[0];if(!file)return;
 try{
  const data=normalizeData(JSON.parse(await file.text()));
  ask('导入备份？','将覆盖本地工作记录。',()=>{db=data;db.accounts.forEach(a=>a.windows=a.windows.filter(w=>w.label==='7d'));dateTab='all';query='';changed('已恢复')},'导入')
 }catch{toast('无效备份')}
 f.value=''
}
function keysHelp(){
 modal('help','快捷键',[['新建任务','N'],['便签','B'],['记日志','L'],['搜索','Ctrl K'],['关闭','Esc']].map(([name,key])=>`<div class="between shortcut">${name}<kbd>${key}</kbd></div>`).join(''))
}
// Only the weekly window is shown in the lightweight prototype.
const weekly=a=>a.windows.find(w=>w.label==='7d');
const names={7:'GPT',6:'Claude',9:'Plus'};
function weekRing(w){
 return `<i class="ring" style="--amount:${w.used}%;--hue:${w.used>=90?'#f57f79':w.used>=70?'#f2aa66':'#6cceaa'}"></i>`
}
function quotaPopover(){
 popup($('quotaBadge'),`<div class="q-mini"><div class="pop-title between">Sub2API <small>7d 已用 · 示例</small></div>${db.accounts.map(a=>{
  const w=weekly(a);return `<label class="choice row" title="${esc(a.name)}"><input type="checkbox" value="${a.id}" ${db.selectedAccounts.includes(a.id)?'checked':''} onchange="toggleAccount(+this.value,this.checked)"><span class="grow">${esc(a.name)} <small>#${a.id}</small></span>${weekRing(w)}${w.used}%</label>`
 }).join('')}</div>`,275)
}
function toggleAccount(id,checked){
 db.selectedAccounts=checked?[...db.selectedAccounts,id]:db.selectedAccounts.filter(n=>n!==id);
 persist();renderFooter()
}
function updateTime(){
 document.querySelectorAll('#timerBadge time').forEach(el=>{
  const t=db.timers.find(t=>t.id===el.dataset.id);if(!t)return;
  const s=Math.max(0,Math.ceil((t.status==='running'?t.endAt-Date.now():t.remaining)/1000));
  const str=(s>=3600?pad(Math.floor(s/3600))+':':'')+pad(Math.floor(s/60)%60)+':'+pad(s%60);
  if(el.textContent!==str)el.textContent=str
 })
}
function renderFooter(){
 const running=db.timers.filter(t=>t.status!=='finished').sort((a,b)=>(a.status==='paused')-(b.status==='paused')||a.endAt-b.endAt);
 const visible=1;
 $('timerBadge').innerHTML=running.length?running.slice(0,visible).map(t=>`<div class="tiny-clock row ${t.status}">
 <button class="row clock-link" title="${esc(t.title)}" onclick="openTimers($('timerBadge'))">${icon(t.mode==='alarm'?'alarm-clock':'timer',15)}<time data-id="${t.id}"></time></button>
 ${t.mode==='countdown'?smallBtn(t.status==='paused'?'play':'pause',t.status==='paused'?'继续':'暂停',`miniClock.change('${t.status==='paused'?'resume':'pause'}','${t.id}')`):''}</div>`).join('')+(running.length>visible?`<button class="muted" onclick="openTimers($('timerBadge'))">+${running.length-visible}</button>`:''):`<button class="clock-link row idle" onclick="openTimers($('timerBadge'))" title="定时器">${icon('timer',16)}--:--</button>`;
 updateTime();
 const selected=db.selectedAccounts.map(id=>db.accounts.find(a=>a.id===id)).filter(Boolean);
 $('quotaBadge').innerHTML=`<button class="row quota-link" title="Sub2API · 7d 已用额度（截图示例）" onclick="quotaPopover()"><small>7d</small>
 ${selected.map(a=>`<span class="q-mini-item row" title="${esc(a.name)} · 7d 已用 ${weekly(a).used}%（示例）">${weekRing(weekly(a))}<span>${names[a.id]}</span><b>${weekly(a).used}%</b></span>`).join('')||icon('plus',13)}<span class="sample">示例</span></button>`;
}
function renderSidebar(){renderFooter()}
function go(dest){if(dest==='timers')openTimers($('timerBadge'))}
document.addEventListener('pointerdown',e=>{if(!e.target.closest('#popover'))closeMenu()});
document.addEventListener('keydown',e=>{
 if(e.isComposing)return;
 if(e.key==='Escape'){
  if($('popover').firstChild)closeMenu();else if(overlayName)closeModal();else if(searchOpen)toggleSearch();
  return
 }
 if(overlayName)return;
 if((e.ctrlKey||e.metaKey)&&e.key.toLowerCase()==='k'){e.preventDefault();closeMenu();if(!searchOpen)toggleSearch();$('find').select();return}
 if(e.ctrlKey||e.altKey||e.metaKey||e.target.closest('input,select,textarea,[contenteditable]'))return;
 switch(e.key.toLowerCase()){
  case 'n':e.preventDefault();newTask();break;
  case 'b':e.preventDefault();noteForm();break;
  case 'l':e.preventDefault();logForm();break;
 }
});
$('shade').onclick=closeModal;
$('main').addEventListener('scroll',()=>{closeMenu();syncScrollMark()});
window.addEventListener('resize',()=>{closeMenu();renderFooter();syncScrollMark()});
// Demo timer is only shown on the first visit with the sample dataset.
if(!db.listPreviewed){
 if(!db.timers.length&&db.tasks.some(t=>t.id==='T004'&&t.title==='优化素材库检索性能')){
  const now=Date.now(),duration=25*60000;
  db.timers.push({id:newId('R'),mode:'countdown',demo:true,title:'专注计时 · 示例',taskId:'T004',status:'running',duration,remaining:duration,endAt:now+duration,createdAt:now,finishedAt:0})
 }
 db.listPreviewed=true
}
db.accounts.forEach(a=>a.windows=a.windows.filter(w=>w.label==='7d'));
persist();render();tickTimers();setInterval(()=>{tickTimers();updateTime()},500);
let day=dayKey(),lateCount=db.tasks.filter(isLate).length;
setInterval(()=>{
 const n=db.tasks.filter(isLate).length;
 if(day!==dayKey()||n!==lateCount){day=dayKey();lateCount=n;renderRows()}
},15000);
