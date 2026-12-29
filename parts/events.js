document.addEventListener('pointerdown',e=>{
 if(!e.target.closest('#popover'))closeMenu();
 if(!e.target.closest('#sidebar,.mobile-menu'))document.body.classList.remove('nav-open')
});
document.addEventListener('keydown',e=>{
 if(e.isComposing)return;
 if(e.key==='Escape'){
  if($('popover').firstChild)closeMenu();
  else if(overlayName)closeModal();else document.body.classList.remove('nav-open');
  return
 }
 if(overlayName){
  if(overlayName==='search'&&e.key==='Enter'&&e.target===$('query')){$('results').firstElementChild?.click();e.preventDefault()}
  if(e.key==='Tab'){
   const fields=$('overlay').querySelectorAll('button:not(:disabled),a,input:not(:disabled),select,textarea');
   const first=fields[0],last=fields[fields.length-1];
   if(e.shiftKey&&document.activeElement===first){last?.focus();e.preventDefault()}
   else if(!e.shiftKey&&document.activeElement===last){first?.focus();e.preventDefault()}
  }return
 }
 if((e.ctrlKey||e.metaKey)&&e.key.toLowerCase()==='k'){e.preventDefault();searchAll();return}
 if(e.ctrlKey||e.altKey||e.metaKey||e.target.closest('input,select,textarea,[contenteditable]'))return;
 switch(e.key.toLowerCase()){
  case 'n':e.preventDefault();taskForm();break;
  case 'b':e.preventDefault();noteForm();break;
  case 'l':e.preventDefault();logForm();break;
 }
});
$('shade').onclick=closeModal;
window.addEventListener('resize',()=>{if(innerWidth<=780)document.body.classList.remove('compact');closeMenu()});
$('main').addEventListener('scroll',closeMenu);
if(innerWidth>780&&innerWidth<1150)document.body.classList.add('compact');
persist();render();tickTimers();setInterval(tickTimers,500);
let lastDate=dayKey();
setInterval(()=>{if(!overlayName&&page==='board'&&!dragging&&(lastDate!==dayKey()||document.querySelectorAll('.lane .late').length!==db.tasks.filter(overdue).length&&dateTab==='all'&&!boardFilter.project&&!boardFilter.priority&&layout==='board')){lastDate=dayKey();render()}},30000);