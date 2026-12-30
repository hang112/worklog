const $ = id => document.getElementById(id);
const esc = (value='')=>String(value??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const icon=(name,size=18)=>`<svg class="ico" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ICONS[name]||''}</svg>`;
const pad=n=>String(n).padStart(2,'0');
function dayKey(value=Date.now()){const d=new Date(value);return `${d.getFullYear()}-${pad(d.getMonth()+1)}-${pad(d.getDate())}`}
function offsetDay(n=0) {const d=new Date();d.setDate(d.getDate()+n);return dayKey(d)}
const hourMin=value=>{const d=new Date(value);return pad(d.getHours())+':'+pad(d.getMinutes())};
const dayName=value=>{const d=new Date(value);return `${d.getMonth()+1}月${d.getDate()}日`};
const fullDate=value=>dayKey(value)+' '+hourMin(value);
const dateInput=ms=>dayKey(ms)+'T'+hourMin(ms);
const shortDate=(v)=>dayKey(v)===dayKey()?'今天':dayKey(v)===offsetDay(-1)?'昨天':dayKey(v)===offsetDay(1)?'明天':dayName(v);
const stateNames={todo:'待办',doing:'进行中',done:'已完结'};
const stateIcons={todo:'circle-dashed',doing:'chart-pie',done:'circle-check'};
const states=Object.keys(stateNames).filter(k=>k!=='done');
const priorities=['P0','P1','P2','P3'];
const noteColors={yellow:'杏黄',green:'薄荷',blue:'雾蓝',pink:'樱粉',purple:'淡紫'};
const storageKey='worklog.prototype.v1';
const kinds={T:'tasks',L:'logs',N:'notes',R:'timers'};
const defaultConfig={notify:false,sound:false,priority:'P2',autoLog:true};
const timerTones={dawn:'晨光',brook:'溪石',sky:'晴空',none:'无'};
const defaultTimerTone=mode=>mode==='alarm'?'dawn':'brook';
const timerTone=t=>typeof t.tone==='string'&&Object.hasOwn(timerTones,t.tone)?t.tone:defaultTimerTone(t.mode);
const isAlarmNotice=t=>t.mode==='alarm'||t.snoozedAlarm===true;
let storageOK=true;
function sampleAccounts(){
 const account=(id,name,platform,sample,windows)=>{
   const sampledAt=Date.parse('2026-12-29T'+sample+'+08:00');
   return {id,name,platform,sampledAt,windows:windows.map(([label,used,mins])=>({label,used,resetAt:mins==null?0:sampledAt+mins*60000}))}
 };
 return [
  account(7,'chatgpt pro 20x','OpenAI','11:16:00',[['5h',0,0],['7d',1,6*1440+1200]]),
  account(6,'claude ultra','Anthropic','11:16:00',[['5h',0,null],['7d',71,2*1440+600],['7d F',4,2*1440+600]]),
  account(9,'chatgpt plus','OpenAI','11:01:10',[['5h',1,245],['7d',0,6*1440+1380]])
 ]
}
function blankData(){return {version:1,tasks:[],notes:[],logs:[],timers:[],counters:{},config:{...defaultConfig},selectedAccounts:[7,6],accounts:sampleAccounts()}}
function demoData(){
 const d=blankData(), now=Date.now();
 const samples=[
 ['整理新版工作台需求','汇总上周访谈反馈，明确首页改版范围。','产品设计','P1','todo',0,0,'18:00'],
 ['补充 API 接入文档','补齐鉴权示例和常见错误码说明。','开放平台','P2','todo',0,1,'16:00'],
 ['准备本周项目周报','','团队协作','P3','todo',0,3,'17:30'],
 ['优化素材库检索性能','排查大批量素材加载慢的问题，优化首屏响应。','素材平台','P0','doing',65,0,'16:30'],
 ['工作台交互原型设计','完成任务详情和快捷操作流程。','产品设计','P1','doing',40,1,'18:00'],
 ['接入自动化构建流程','配置测试环境，验证发布脚本。','基础工程','P2','doing',25,4,'12:00'],
 ['确认接口联调排期','已发联调清单，等后端确认可用时间。','开放平台','P1','doing',80,-1,'18:00'],
 ['收集设计评审反馈','已同步最新设计稿，等待产品组评审意见。','产品设计','P2','doing',60,1,'15:00'],
 ['申请测试环境权限','','基础工程','P2','doing',50,2,'12:00'],
 ['跟踪新版本上线表现','持续观察崩溃率和接口耗时，每日同步数据。','素材平台','P1','doing',70,2,'18:00'],
 ['跟进 AI 工具使用情况','每周汇总各组的使用反馈和额度消耗。','团队协作','P2','doing',35,6,'17:00'],
 ['完成登录页适配','桌面和移动端验证通过。','产品设计','P2','done',100,-1,'19:30'],
 ['更新素材分类规范','补齐命名规则。','素材平台','P1','done',100,0,'15:00']
 ];
 d.tasks=samples.map(([title,description,project,priority,status,progress,delta,time],i)=>({
   id:'T'+String(i+1).padStart(3,'0'),title,description,project,priority,status,progress,due:offsetDay(delta)+'T'+time,createdAt:now-(6+i)*86400000,updatedAt:now-i*720000,completedAt:status==='done'?now-(i===11?86400000:2200000):0,prevStatus:'doing',prevProgress:70
 }));
 const notes=[
 ['评审会要点','周四下午 3 点，准备新版工作台原型。\n\n· 确认首页信息层级\n· 演示任务进展和历史记录\n· 确定下期排期','yellow',true],
 ['素材库优化思路','缩略图按需加载，保留最近使用的筛选条件。关注弱网下的首屏表现。','green',false],
 ['周报备忘','本周交付、风险和下周计划。附上接口响应时间的对比结果。','blue',false],
 ['快捷操作','Ctrl + K  全局搜索\nN  新建任务\nB  新建便签\nL  记日志','pink',false]
 ];
 d.notes=notes.map(([title,text,color,pinned],i)=>({id:'N00'+(i+1),title,text,color,pinned,createdAt:now-(i+1)*86400000,updatedAt:now-i*86400000}));
 const events=[[4,'排查到缩略图请求重复，已合并同批请求。',1],[13,'任务已完结',1.3],[10,'上线后首轮数据平稳，继续观察两天。',2.3],[5,'已完成主看板和详情页草图。',3.2],[7,'联调清单已发给后端，明天跟进。',23],[12,'任务已完结',24],[4,'完成第一轮慢查询排查。',25],[8,'已提交评审。',27],[10,'补充崩溃监控。',48],[11,'和各组同步采集口径。',49],[2,'收集常见鉴权问题。',52],[7,'确认接口清单。',61],[10,'灰度发布完成。',72]];
 d.logs=events.map(([idx,text,h],i)=>({id:'L'+String(i+1).padStart(3,'0'),taskId:d.tasks[idx-1].id,text,kind:text==='任务已完结'?'auto':'manual',completed:false,createdAt:now-h*3600000,updatedAt:now-h*3600000}));
 return d
}
function validData(x){
 const stamp=n=>Number.isFinite(n)&&n>=0&&n<8640000000000000, str=v=>typeof v==='string';
 if(!x||x.version!==1||!x.config||!priorities.includes(x.config.priority)||!['autoLog','notify','sound'].every(k=>typeof x.config[k]==='boolean'))return false;
 if(!Array.isArray(x.selectedAccounts)||x.selectedAccounts.some(n=>![6,7,9].includes(n)))return false;
 for(const [letter,key] of Object.entries(kinds)){
  if(!Array.isArray(x[key])||new Set(x[key].map(t=>t.id)).size!==x[key].length)return false;
  for(const t of x[key]){
   if(!str(t.id)||!(new RegExp('^'+letter+'[0-9]{1,12}$')).test(t.id)||!stamp(t.createdAt))return false;
   if(letter!=='L'&&!str(t.title))return false;
   if(letter!=='R'&&!stamp(t.updatedAt))return false;
   if(letter==='T'&&(!Object.hasOwn(stateNames,t.status)||!priorities.includes(t.priority)||!str(t.project)||!str(t.description)||!Number.isInteger(t.progress)||t.progress<0||t.progress>100||!str(t.due)||(t.due&&(!/^\d{4}-\d\d-\d\dT\d\d:\d\d$/.test(t.due)||isNaN(Date.parse(t.due))))||!stamp(t.completedAt)||!states.includes(t.prevStatus)||!Number.isInteger(t.prevProgress)||t.prevProgress<0||t.prevProgress>99||((t.status==='done')!==(t.progress===100))))return false;
   if(letter==='N'&&(!str(t.text)||!Object.hasOwn(noteColors,t.color)||typeof t.pinned!=='boolean'))return false;
   if((letter==='L'||letter==='R')&&(!str(t.taskId)||(t.taskId&&!x.tasks.some(a=>a.id===t.taskId))))return false;
   if(letter==='L'&&(!str(t.text)||!['auto','manual'].includes(t.kind)||('completed' in t&&typeof t.completed!=='boolean')))return false;
   if(letter==='R'&&(!['countdown','alarm'].includes(t.mode)||!['running','paused','finished'].includes(t.status)||![t.duration,t.remaining,t.endAt].every(stamp)))return false;
  }
 }
 return true
}
function normalizeData(data){
 // Backups can contain retired states on active tasks or as the state to restore on reopen.
 if(Array.isArray(data?.tasks))for(const t of data.tasks){
  if(['waiting','tracking'].includes(t?.status))t.status='doing';
  if(['waiting','tracking'].includes(t?.prevStatus))t.prevStatus='doing'
 }
 if(!validData(data))throw Error('备份格式不正确，请选择 Worklog 导出的 JSON 文件');
 for(const t of data.timers){
  t.tone=timerTone(t);
  t.snoozedAlarm=t.mode==='countdown'&&t.snoozedAlarm===true
 }
 for(const l of data.logs)l.completed=l.kind==='manual'&&!!l.taskId&&l.completed===true;
 data.accounts=sampleAccounts();
 data.selectedAccounts=[...new Set(data.selectedAccounts)];
 data.counters=Object.fromEntries(Object.keys(kinds).map(k=>[k,Number.isSafeInteger(data.counters?.[k])?data.counters[k]:0]));
 return data
}
function loadData(){
 try{const v=localStorage.getItem(storageKey);if(v)return normalizeData(JSON.parse(v))}
 catch{storageOK=false}
 return demoData()
}
let db=loadData();
function persist(){
 if(!storageOK)return;
 try{localStorage.setItem(storageKey,JSON.stringify(db))}
 catch{storageOK=false; toast('本地存储不可用，请在关闭前导出备份');renderSidebar()}
}
function newId(prefix){
 let max=db.counters[prefix]||0;
 for(const item of db[kinds[prefix]])max=Math.max(max,Number(item.id.slice(1)));
 db.counters[prefix]=max+1;
 return prefix+String(max+1).padStart(3,'0')
}
function addLog(text,taskId='',kind='manual',createdAt=Date.now()){
 const log={id:newId('L'),taskId,text,kind,completed:false,createdAt,updatedAt:Date.now()};db.logs.unshift(log);return log
}
function saveTask(patch){
 const prev=patch.id?db.tasks.find(t=>t.id===patch.id):null;
 const t=prev?{...prev,...patch}:{description:'',project:'',priority:db.config.priority,status:'todo',progress:0,due:'',prevStatus:'doing',prevProgress:0,completedAt:0,...patch,id:newId('T'),createdAt:Date.now()};
 const changes=[];
 if(prev?.status==='done'&&patch.status&&patch.status!=='done'){
   t.progress=patch.progress<100?patch.progress:(prev.prevProgress||0);t.completedAt=0;changes.push('重新打开任务');
 }
 if(t.status==='done'||t.progress>=100){
   if(prev?.status!=='done'){
     t.prevStatus=prev?.status||'doing';t.prevProgress=prev?.progress||0;t.completedAt=Date.now();
     changes.push('任务已完结')
   }
   t.status='done';t.progress=100
 }else if(!prev)changes.push('新建任务')
 else{
   if(prev.status!==t.status)changes.push(`${stateNames[prev.status]} → ${stateNames[t.status]}`);
   if(prev.progress!==t.progress)changes.push(`进度 ${prev.progress}% → ${t.progress}%`)
 }
 if(prev&&!changes.length&&['title','project','priority','description','due'].some(k=>t[k]!==prev[k]))changes.push('更新任务详情');
 t.updatedAt=Date.now();
 if(prev)Object.assign(prev,t);else db.tasks.unshift(t);
 if(db.config.autoLog&&changes.length)addLog(changes.join(' · '),t.id,'auto');
 return t
}
function deleteTask(id){
 db.tasks=db.tasks.filter(t=>t.id!==id);
 for(const log of db.logs)if(log.taskId===id){log.taskId='';log.completed=false}
 for(const timer of db.timers)if(timer.taskId===id)timer.taskId=''
}
