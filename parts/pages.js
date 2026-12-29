let logRange='7',logKind='all',logDate=dayKey();
function visibleLogs(){
 return db.logs.filter(l=>(logKind==='all'||l.kind===logKind)&&(logRange==='all'||(logRange==='date'?dayKey(l.createdAt)===logDate:dayKey(l.createdAt)>=offsetDay(1-Number(logRange))))).sort((a,b)=>b.createdAt-a.createdAt)
}
function logsHTML(){
 const logs=visibleLogs();let last='';
 const entries=logs.map(l=>{
  const key=dayKey(l.createdAt),task=getTask(l.taskId),heading=last===key?'':`<h3 class="log-date">${shortDate(l.createdAt)} <small class="muted">${key}</small></h3>`;last=key;
  return heading+`<div class="log-event row">
   <time>${hourMin(l.createdAt)}</time><span class="log-icon ${l.kind}">${icon(l.kind==='auto'?'activity':'notebook-pen',16)}</span>
   <div class="grow"><div class="row wrap"><small class="muted">${l.kind==='manual'?'手动记录':'任务动态'}</small>${task?`<button class="text-btn" onclick="taskForm('${task.id}')">${esc(task.title)}</button>`:''}</div><p class="pre">${esc(l.text)}</p></div>
   ${l.kind==='manual'?`<button class="icon-btn" title="编辑日志" onclick="logForm('${l.id}')">${icon('pencil',15)}</button>`:''}
   <button class="icon-btn" title="删除日志" onclick="removeLog('${l.id}')">${icon('trash-2',15)}</button></div>`
 }).join('');
 return `<div class="subbar row wrap"><select class="control narrow" aria-label="日志时间范围" onchange="logRange=this.value;render()">${options({'1':'今天','7':'近 7 天','30':'近 30 天',date:'指定日期',all:'全部时间'},logRange)}</select>
 ${logRange==='date'?`<input class="control narrow" aria-label="选择日期" type="date" value="${logDate}" onchange="logDate=this.value;render()">`:''}
 <select class="control narrow" aria-label="日志类型" onchange="logKind=this.value;render()">${options({all:'全部类型',manual:'手动记录',auto:'任务动态'},logKind)}</select>
 <span class="muted small">共 ${logs.length} 条</span><div class="grow"></div>
 <button class="btn" ${logs.length?'':'disabled'} onclick="exportLogs()">${icon('download',16)}导出 Markdown</button></div>
 <div class="log-list">${entries||`<div class="empty">${icon('notebook-pen',32)}暂无日志<button class="btn" onclick="logForm()">写第一条记录</button></div>`}</div>`
}
function exportLogs(){
 let output='# 工作日志\n',last='';
 for(const l of visibleLogs()){
  if(last!==dayKey(l.createdAt)){last=dayKey(l.createdAt);output+='\n## '+last+'\n\n'}
  const t=getTask(l.taskId);output+='- '+hourMin(l.createdAt)+' '+(t?'【'+t.title+'】 ':'')+l.text.replaceAll('\n','\n  ')+'\n'
 }
 downloadText('Worklog-'+dayKey()+'.md',output,'text/markdown')
}
let pinnedOnly=false;
function notesHTML(){
 const notes=db.notes.filter(n=>!pinnedOnly||n.pinned).sort((a,b)=>Number(b.pinned)-Number(a.pinned)||b.updatedAt-a.updatedAt);
 return `<div class="subbar between"><span>共 ${notes.length} 条便签</span><button class="btn ${pinnedOnly?'selected-btn':''}" onclick="pinnedOnly=!pinnedOnly;render()">${icon('pin',15)}${pinnedOnly?'显示全部':'只看置顶'}</button></div>
 <div class="notes-grid">${notes.map(n=>`<article class="paper ${n.color}" role="button" tabindex="0" onclick="noteForm('${n.id}')" onkeydown="if(['Enter',' '].includes(event.key)&&event.target===this){event.preventDefault();this.click()}">
 <div class="between"><h3 class="ellipsis">${esc(n.title||'未命名便签')}</h3><button class="icon-btn ${n.pinned?'pinned':''}" title="${n.pinned?'取消置顶':'置顶'}" onclick="event.stopPropagation();pinNote('${n.id}')">${icon(n.pinned?'pin-off':'pin',16)}</button></div>
 <p class="pre">${esc(n.text)}</p>
 <div class="row"><small class="grow muted">${shortDate(n.updatedAt)} ${hourMin(n.updatedAt)}</small>
 <button class="icon-btn" title="转为任务" onclick="event.stopPropagation();taskForm('','todo','${n.id}')">${icon('list-todo',17)}</button>
 <button class="icon-btn" title="删除便签" onclick="event.stopPropagation();removeNote('${n.id}')">${icon('trash-2',15)}</button></div>
 </article>`).join('')}</div>${!notes.length?`<div class="empty">${icon('sticky-note',32)}${pinnedOnly?'暂无置顶便签':'暂无便签，按 B 快速记录'}</div>`:''}`
}
const examples={
 '查询未完成任务':'worklog task list --status active --json',
 '新建一条任务':'worklog task add --title "核对发布清单" --priority P1 --status doing --progress 30',
 '记录工作日志':'worklog log add --text "已提交评审，周五跟进"',
 '新建便签':'worklog note add --title "会议速记" --text "周五回访" --color green',
 '10 秒提醒':'worklog timer add --title "起身活动" --seconds 10',
 '查询账号额度':'worklog quota list --json',
 '查看配置':'worklog config get --json',
 '所有命令':'worklog --help'
};
let commandText=examples['查询账号额度'],cliOutput='',cliDone='',cliHistory=[],histPos=0;
function cliHTML(){
 return `<div class="subbar row wrap"><span class="indicator">模拟器</span>命令会读写当前原型数据，仅在此页内执行。未安装系统 CLI。</div>
 <div class="cli-layout"><div class="console">
 <div class="console-bar row">${icon('square-terminal',17)} worklog <span class="grow"></span><button class="row" onclick="copyResult()">${icon('copy',14)}复制结果</button><button onclick="cliOutput='';cliDone='';render()">清屏</button></div>
 <pre class="pre" id="out">${cliDone?'$ '+esc(cliDone)+'\n\n'+esc(cliOutput):'Worklog CLI  ·  本地模拟\n\n在下方输入命令，按 Enter 执行。\n使用 ↑ ↓ 查看历史命令。\n\n$ worklog --help'}</pre>
 <form class="cmd row" onsubmit="event.preventDefault();runCLI()"><b>$</b><input id="cliLine" spellcheck="false" aria-label="CLI 命令" value="${esc(commandText)}" oninput="commandText=this.value" onkeydown="commandHistory(event)"><button class="btn primary" type="submit">执行 ${icon('corner-down-left',14)}</button></form></div>
 <div class="box cli-examples"><h3>命令示例</h3>${Object.keys(examples).map((label,i)=>`<button class="menu-item" onclick="fillCLI(${i})">${label}<span class="grow"></span>${icon('arrow-left',15)}</button>`).join('')}<p class="muted small">点选示例填入命令，确认后执行。</p></div></div>`
}
function commandHistory(e){
 if(!['ArrowUp','ArrowDown'].includes(e.key)||!cliHistory.length)return;
 e.preventDefault();histPos=Math.min(cliHistory.length,Math.max(0,histPos+(e.key==='ArrowUp'?-1:1)));commandText=$('cliLine').value=cliHistory[histPos]||''
}
function fillCLI(i){commandText=$('cliLine').value=Object.values(examples)[i];$('cliLine').focus()}
function runCLI(){
 const line=$('cliLine').value.trim();if(!line)return;
 const result=simulateCLI(line);cliOutput=JSON.stringify(result,null,2);cliDone=line;cliHistory.push(line);histPos=cliHistory.length;commandText='';
 persist();render();$('cliLine').focus()
}
async function copyResult(){
 try{await navigator.clipboard.writeText(cliOutput||$('out').textContent);toast('已复制到剪贴板')}
 catch{const range=document.createRange();range.selectNodeContents($('out'));getSelection().removeAllRanges();getSelection().addRange(range);toast('已选中结果，请按 Ctrl + C 复制')}
}
function prefRow(title,desc,control){return `<div class="pref-row between wrap"><div><strong>${title}</strong><div class="muted small">${desc}</div></div>${control}</div>`}
function toggleSetting(key,label){
 return `<label class="switch"><input type="checkbox" aria-label="${label}" ${db.config[key]?'checked':''} onchange="configure('${key}',this.checked)"><span></span></label>`
}
function settingsHTML(){
 return `<div class="settings-wrap"><section class="box"><h3>任务与日志</h3>
 ${prefRow('默认优先级','P0 最高，P3 最低',`<select class="control narrow" aria-label="默认优先级" onchange="configure('priority',this.value)">${listOpts(priorities,db.config.priority)}</select>`)}
 ${prefRow('自动记录任务动态','创建、修改进度或切换状态时写入工作日志',toggleSetting('autoLog','自动记录任务动态'))}</section>
 <section class="box"><h3>提醒</h3>
 ${prefRow('系统通知','页面打开时始终提供站内提醒。关闭网页后无法准时通知。',toggleSetting('notify','系统通知'))}
 ${prefRow('提示音','计时结束时播放一声提示音',toggleSetting('sound','提示音'))}</section>
 <section class="box"><h3>本地数据</h3>
 ${prefRow('JSON 备份','数据存储在当前浏览器中。更换路径或清除浏览器数据可能导致记录丢失。',`<div class="row"><button class="btn" onclick="exportBackup()">${icon('download',15)}导出</button><button class="btn" onclick="$('fileInput').click()">${icon('upload',15)}导入</button><input type="file" accept=".json" id="fileInput" hidden onchange="readBackup(this)"></div>`)}
 ${prefRow('恢复示例数据','用预置示例替换当前内容和偏好设置。','<button class="btn" onclick="resetData(true)">恢复示例</button>')}
 ${prefRow('清空工作记录','清空全部任务、日志、便签和计时记录，保留偏好与账号选择。','<button class="btn danger" onclick="resetData(false)">清空记录</button>')}</section>
 <section class="box"><h3>快捷键</h3><div class="key-row row wrap">${[['Ctrl K','搜索'],['N','新建任务'],['B','新建便签'],['L','记日志'],['Esc','关闭']].map(([key,label])=>`<span><kbd>${key}</kbd> ${label}</span>`).join('')}</div></section></div>`
}
async function configure(key,value){
 if(key==='notify'&&value){
  try{if(!window.Notification||await Notification.requestPermission()!=='granted')throw Error()}
  catch{render();toast('未获得系统通知权限，仍会弹出站内提醒');return}
 }
 db.config[key]=value;persist();render();toast('设置已保存')
}
function exportBackup(){
 const {accounts,...data}=db;downloadText('Worklog-'+dayKey()+'.json',JSON.stringify(data,null,2),'application/json')
}
function replaceData(next){
 db=next;dateTab='all';boardFilter={priority:'',project:''};pinnedOnly=false;cliDone=cliOutput='';commandText=examples['查询账号额度'];cliHistory=[];histPos=0;logRange='7';logKind='all';doneRange='all';prefillTimer();changed('本地数据已更新')
}
async function readBackup(input){
 const f=input.files[0];if(!f)return;
 try{
  const data=normalizeData(JSON.parse(await f.text()));input.value='';
  ask('导入本地备份？',`备份中有 ${data.tasks.length} 项任务、${data.logs.length} 条日志、${data.notes.length} 条便签和 ${data.timers.length} 个计时器。将覆盖当前数据和设置，请先导出备份。`,()=>replaceData(data),'确认覆盖')
 }catch{input.value='';toast('无法读取，请使用 Worklog 导出的有效 JSON 备份')}
}
function resetData(demo){
 ask(demo?'恢复全部示例？':'清空工作记录？','当前工作记录将被覆盖，无法撤销。重要数据请先导出备份。',()=>replaceData(demo?demoData():{...blankData(),config:db.config,selectedAccounts:db.selectedAccounts}),demo?'确认恢复':'确认清空')
}