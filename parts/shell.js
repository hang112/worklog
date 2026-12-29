let page='board',overlayName='',previousFocus=null,confirmAction=null,toastAction=null;
const navList={
 board:['任务看板','columns-3','新建任务','taskForm()'],
 logs:['工作日志','notebook-text','记日志','logForm()'],
 done:['已完结','circle-check-big'],
 notes:['便签','sticky-note','新建便签','noteForm()'],
 timers:['定时器','timer'],
 quota:['额度监控','gauge','选择账号','selectAccounts()'],
 cli:['CLI 控制台','square-terminal'],
 settings:['设置','settings']
};
function navLink(k,n){
 const [label,symbol]=navList[k];
 return `<button class="nav-btn ${page===k?'active':''}" title="${label}" onclick="go('${k}')" ${page===k?'aria-current="page"':''}>${icon(symbol,18)}<span>${label}</span>${n?`<em class="${k==='timers'?'live':''}">${n}</em>`:''}</button>`
}
function renderSidebar(){
 const accounts=chosenAccounts(), activeTimers=db.timers.filter(t=>t.status==='running');
 $('sidebar').innerHTML=`<div class="logo">
 <svg class="brand" viewBox="0 0 36 36" aria-hidden="true"><rect width="36" height="36" rx="10" fill="#e56532"/><path d="M7.6 11.5l5.1 13L18 12l5.1 12.5 5.3-13" stroke="#fff" fill="none" stroke-width="3.6" stroke-linecap="round" stroke-linejoin="round"/><circle cx="28.3" cy="11.5" r="1.85" fill="#ffdfb8"/></svg><span>Worklog</span>
 <button class="icon-btn" title="折叠 / 展开侧栏" onclick="toggleSide()">${icon('panel-left',16)}</button></div>
 <nav class="nav">
 <div class="nav-label">工作空间</div>
 ${navLink('board',db.tasks.filter(t=>t.status!=='done').length)}
 ${navLink('logs') }${navLink('done')}
 <div class="nav-rule"></div>
 ${navLink('notes',db.notes.length)}${navLink('timers',activeTimers.length)}${navLink('quota')}
 </nav>
 <button class="side-quotas" onclick="go('quota')" title="查看 Sub2API 各窗口的已用额度">
 <div class="between"><b>Sub2API</b><small class="row">已用 · 示例 ${icon('chevron-right',12)}</small></div>
 ${accounts.map(a=>{
   const weekly=a.windows.filter(w=>w.label.startsWith('7d'));
   return `<div class="mini"><div class="between mini-label"><span class="ellipsis">${esc(a.name)}</span></div>${weekly.map(w=>`<div class="mini-bar row"><span>${w.label}</span><div class="meter grow" style="--fill:${usageColor(w.used)}"><i style="width:${w.used}%;min-width:${w.used?3:0}px"></i></div><strong>${w.used}%</strong></div>`).join('')}</div>`
 }).join('')||'<div class="mini muted">＋ 选择监控账号</div>'}
 </button>
 <div class="art" aria-hidden="true">${ART}</div>
 <div class="side-end">${navLink('cli')}${navLink('settings')}
 <div class="row saved"><i class="${storageOK?'':'bad'}"></i>${storageOK?'数据已保存到本机':'存储不可用，请导出'}</div></div>`
}
function toggleSide(){document.body.classList.toggle('compact')}
function go(k){
 closeModal();closeMenu();document.body.classList.remove('nav-open');
 if(k==='board'){dateTab='all';boardFilter={priority:'',project:''}}
 page=k;render();$('main').scrollTop=0
}
function render(){
 renderSidebar();const [title,,action,cb]=navList[page];
 document.title=title+' · Worklog';
 const content={board:boardHTML,logs:logsHTML,done:doneHTML,notes:notesHTML,timers:timersHTML,quota:quotaHTML,cli:cliHTML,settings:settingsHTML}[page]();
 $('main').innerHTML=`<header class="top">
 <button class="icon-btn mobile-menu" onclick="document.body.classList.add('nav-open')" aria-label="导航">${icon('menu')}</button>
 <h1>${title}</h1><span class="page-date row">${dayName(Date.now())} 星期${'日一二三四五六'[new Date().getDay()]}</span>
 <div class="grow"></div>
 <button class="search-trigger" onclick="searchAll()" title="全局搜索">${icon('search',16)}<span>搜索</span><kbd>Ctrl K</kbd></button>
 ${action?`<button class="btn primary" onclick="${cb}">${icon('plus',18)}${action}</button>`:''}
 </header><div id="content">${content}</div>`;
}
function searchAll(){
 modal('search','',`<div class="search-box">${icon('search',21)}<input id="query" autofocus placeholder="搜索任务、日志、便签和定时器" oninput="searchResults()"><button class="icon-btn" onclick="closeModal()" title="关闭">${icon('x')}</button></div><div id="results" class="results"></div>`,'','wide');
 searchResults()
}
function searchResults(){
 const q=$('query').value.trim().toLowerCase(), matches=[];
 function add(title,meta,ico,cb,text){
   if([title,meta,text].join(' ').toLowerCase().includes(q))matches.push(`<button class="result flex" onclick="closeModal();${cb}">${icon(ico,17)}<span class="grow ellipsis">${esc(title)}</span><small class="muted">${esc(meta)}</small></button>`)
 }
 for(const t of db.tasks)add(t.title,t.id+' · '+stateNames[t.status],stateIcons[t.status],`taskForm('${t.id}')`,t.description+' '+t.project+' '+t.priority);
 for(const n of db.notes)add(n.title||n.text,'便签','sticky-note',`noteForm('${n.id}')`,n.text);
 for(const l of db.logs)add(l.text,'日志 · '+dayKey(l.createdAt),'notebook-text',`logForm('${l.id}')`,l.taskId);
 for(const r of db.timers)add(r.title,'定时器','timer',"go('timers')",r.id);
 $('results').innerHTML=matches.join('')||'<div class="empty">没有找到匹配的记录</div>'
}