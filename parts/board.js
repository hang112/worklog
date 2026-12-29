let dateTab='all',layout='board',sortBy='default',boardFilter={priority:'',project:''};
const getTask=id=>db.tasks.find(t=>t.id===id);
const taskLogs=id=>db.logs.filter(l=>l.taskId===id).sort((a,b)=>b.createdAt-a.createdAt);
const dueTime=t=>t.due?Date.parse(t.due):Infinity;
const overdue=t=>t.status!=='done'&&dueTime(t)<Date.now();
const today=t=>t.due.slice(0,10)===dayKey();
const projects=()=>[...new Set(db.tasks.map(t=>t.project).filter(Boolean))];
const sortLabels={default:'默认顺序',priority:'按优先级',due:'按截止时间',updated:'最近更新'};
function badge(p){return `<span class="priority ${p}"><svg width="12" height="12" viewBox="0 0 12 12" aria-hidden="true">${[0,1,2].map((n)=>`<rect x="${1+n*3.7}" y="${7-n*2.7}" width="2.4" height="${4+n*2.7}" rx=".7" fill="currentColor" opacity="${n<Math.max(1,4-Number(p[1]))?1:.25}"/>`).join('')}</svg>${p}</span>`}
function progressHTML(t){return `<div class="progress row ${t.status}"><div class="meter grow"><i style="width:${t.progress}%"></i></div><span>${t.progress}%</span></div>`}
function dueLabel(t){
 const late=overdue(t),date=t.due?shortDate(t.due):'未设截止';
 return `<span class="row due ${late?'late':today(t)?'today':''}" title="${t.due?fullDate(t.due):'未设截止时间'}">${icon('calendar-days',14)}${date+(t.due?' '+hourMin(t.due):'')+(late?' · 逾期':'')}</span>`
}
function boardHTML(){
 const all=db.tasks.filter(t=>t.status!=='done');
 const eligible=all.filter(t=>(!boardFilter.project||t.project===boardFilter.project)&&(!boardFilter.priority||t.priority===boardFilter.priority));
 const tabs={all:['全部任务',eligible],today:['今日截止',eligible.filter(today)],late:['已逾期',eligible.filter(overdue)]}, tasks=tabs[dateTab][1];
 if(sortBy==='priority')tasks.sort((a,b)=>a.priority.localeCompare(b.priority));
 if(sortBy==='due')tasks.sort((a,b)=>dueTime(a)-dueTime(b));
 if(sortBy==='updated')tasks.sort((a,b)=>b.updatedAt-a.updatedAt);
 const count=Object.values(boardFilter).filter(Boolean).length;
 return `<div class="board-tools between">
 <div class="tabs">${Object.entries(tabs).map(([k,[name,items]])=>`<button class="tab ${dateTab===k?'active':''} ${k}" onclick="dateTab='${k}';render()">${name}<b>${items.length}</b></button>`).join('')}</div>
 <div class="row toolset">
 <button class="btn plain ${count?'on':''}" onclick="filterPopup(this)" title="筛选任务">${icon('list-filter',16)}<span>筛选</span>${count||''}</button>
 <button class="btn plain ${sortBy!=='default'?'on':''}" onclick="sortMenu(this)" title="排序">${icon('arrow-up-down',15)}<span>${sortBy==='default'?'排序':sortLabels[sortBy]}</span></button>
 <div class="view-switch">${[['board','columns-3','看板视图'],['list','list','列表视图']].map(([k,s,n])=>`<button class="icon-btn ${layout===k?'selected':''}" title="${n}" aria-pressed="${layout===k}" onclick="layout='${k}';render()">${icon(s,16)}</button>`).join('')}</div>
 </div></div>
 ${count?`<div class="active-filter row">${esc(Object.values(boardFilter).filter(Boolean).join(' · '))}<button class="text-btn" onclick="boardFilter={priority:'',project:''};render()">清空筛选 ×</button></div>`:''}
 ${layout==='board'?`<div class="lanes">${states.map(k=>lane(k,tasks.filter(t=>t.status===k))).join('')}</div>`:taskTable(tasks)}`
}
function lane(k,tasks){
 return `<section class="lane ${k}" data-lane="${k}" ondragover="dragOver(event,this)" ondragleave="if(!this.contains(event.relatedTarget))this.classList.remove('over')" ondrop="dropTask(event,'${k}')">
 <div class="lane-head row"><span class="state-ico">${icon(stateIcons[k],18)}</span><h3>${stateNames[k]}</h3><b>${tasks.length}</b>
 <button title="添加到${stateNames[k]}" class="icon-btn" onclick="taskForm('','${k}')">${icon('plus',17)}</button></div>
 ${tasks.map(taskCard).join('')}
 <button class="lane-add row" onclick="taskForm('','${k}')">${icon('plus',15)} 添加任务</button></section>`
}
function taskCard(t){
 const logs=taskLogs(t.id).length;
 return `<article class="task-card" tabindex="0" role="button" draggable="true" aria-label="查看任务 ${esc(t.title)}" onclick="taskForm('${t.id}')" onkeydown="if(['Enter',' '].includes(event.key)&&event.target===this){event.preventDefault();this.click()}" ondragstart="startDrag(event,'${t.id}')" ondragend="endDrag()">
 <div class="card-head row">${badge(t.priority)}<span class="project ellipsis">${esc(t.project||'未分组')}</span><button class="icon-btn more" aria-label="任务操作" title="任务操作" onclick="event.stopPropagation();taskMenu(this,'${t.id}')">${icon('ellipsis',18)}</button></div>
 <h3>${esc(t.title)}</h3>${t.description?`<p class="card-description">${esc(t.description)}</p>`:''}
 ${progressHTML(t)}
 <div class="card-footer between">${dueLabel(t)}<span class="row comments" title="跟进记录">${icon('message-square',13)}${logs}</span></div>
 </article>`
}
function taskTable(tasks,done=false){
 return tasks.length?`<div class="task-table"><table><thead><tr><th>任务名称</th><th>优先级</th><th>状态</th><th>进度</th><th>${done?'完结时间':'截止时间'}</th><th></th></tr></thead><tbody>${tasks.map(t=>`<tr onclick="taskForm('${t.id}')"><td><button class="table-title">${esc(t.title)}</button><small class="muted">${esc(t.project)}</small></td><td>${badge(t.priority)}</td><td class="${t.status}"><span class="row"><span class="state-ico">${icon(stateIcons[t.status],15)}</span>${stateNames[t.status]}</span></td><td>${progressHTML(t)}</td><td>${done?fullDate(t.completedAt):dueLabel(t)}</td><td><button class="icon-btn" title="任务操作" onclick="event.stopPropagation();taskMenu(this,'${t.id}')">${icon('ellipsis')}</button></td></tr>`).join('')}</tbody></table></div>`:`<div class="empty">${icon('inbox',34)}${done?'暂无已完结任务':'当前没有匹配的任务'}</div>`
}
let doneRange='all';
function doneHTML(){
 const tasks=db.tasks.filter(t=>t.status==='done'&&(doneRange==='all'||dayKey(t.completedAt)>=offsetDay(-Number(doneRange)+1))).sort((a,b)=>b.completedAt-a.completedAt);
 return `<div class="subbar between"><span>共 ${tasks.length} 项已完结</span><select class="control narrow" aria-label="完结时间范围" onchange="doneRange=this.value;render()">${options({all:'全部时间',1:'今天',7:'近 7 天',30:'近 30 天'},doneRange)}</select></div>${taskTable(tasks,true)}`
}
function filterPopup(button){
 popup(button,`<div class="filter-box fields"><label class="field">优先级<select class="control" id="filterP"><option value="">全部优先级</option>${listOpts(priorities,boardFilter.priority)}</select></label>
 <label class="field">项目<select class="control" id="filterProject"><option value="">全部项目</option>${listOpts(projects(),boardFilter.project)}</select></label>
 <div class="between"><button class="btn plain" onclick="boardFilter={priority:'',project:''};closeMenu();render()">重置</button><button class="btn primary" onclick="boardFilter={priority:$('filterP').value,project:$('filterProject').value};closeMenu();render()">应用</button></div></div>`,245)
}
function sortMenu(btn){popup(btn,Object.entries(sortLabels).map(([k,v])=>item(v,k===sortBy?'check':'arrow-up-down',`sortBy='${k}';render()`,k===sortBy?'active':'')).join(''))}
function taskMenu(btn,id){
 const t=getTask(id);
 popup(btn,item('查看 / 编辑','square-pen',`taskForm('${id}')`)+item('写跟进日志','notebook-pen',`logForm('','${id}')`)+item('创建提醒','alarm-clock',`taskTimer('${id}')`)+'<hr>'+
 (t.status==='done'?item('重新打开','archive-restore',`reopen('${id}')`):item('标记完结','circle-check-big',`complete('${id}')`)+states.filter(k=>k!==t.status).map(k=>item('移至'+stateNames[k],stateIcons[k],`moveTask('${id}','${k}')`)).join(''))+'<hr>'+item('删除任务','trash-2',`removeTask('${id}')`,'danger'))
}
let dragging='';
function startDrag(e,id){dragging=id;e.dataTransfer.setData('text/plain',id);e.dataTransfer.effectAllowed='move';e.currentTarget.classList.add('dragging');closeMenu()}
function endDrag(){dragging='';document.querySelectorAll('.over,.dragging').forEach(el=>el.classList.remove('over','dragging'))}
function dragOver(e,lane){if(dragging){e.preventDefault();lane.classList.add('over')}}
function dropTask(e,k){e.preventDefault();const id=dragging;endDrag();if(id)moveTask(id,k)}
function taskTimer(id){prefillTimer(id);go('timers')}