function chosenAccounts() {
  return db.selectedAccounts.map(id => db.accounts.find(a => a.id === id)).filter(Boolean);
}
function usageColor(n) {
  return n >= 90 ? 'var(--red)' : n >= 70 ? '#d67a35' : '#398c79';
}
function quotaIdentity(a) {
  return `<span class="q-avatar ${a.platform === 'Anthropic' ? 'q-cl' : ''}" aria-hidden="true">${a.platform === 'Anthropic' ? 'C' : 'G'}</span>
    <span class="grow"><strong>${esc(a.name)}</strong><small class="muted">${esc(a.platform)} · #${a.id}</small></span>`;
}
function quotaWindow(w, sampledAt) {
  const left = Math.round((w.resetAt-sampledAt)/60000);
  const span = [Math.floor(left/1440)+' 天', Math.floor(left%1440/60)+' 小时', left%60+' 分钟'].filter(p=>!p.startsWith('0 ')).join(' ');
  const resetLabel = left>0 ? '采样时剩余 '+span+' 重置' : left===0 ? '采样时已到重置时间' : '';
  const reset = w.resetAt ? '预计 ' + fullDate(w.resetAt) + ' 重置' : '暂无重置时间';
  return `<div class="q-window">
    <div class="between"><b>${esc(w.label)}</b><small>剩余 ${100-w.used}%</small></div>
    <div class="q-value"><strong>${w.used}<span>%</span></strong> 已用</div>
    <div class="meter" style="--fill:${usageColor(w.used)}"><i style="width:${w.used}%;min-width:${w.used ? 3 : 0}px"></i></div>
    <small class="row">${icon('clock-3',13)}${reset}</small>${resetLabel?`<small class="q-until">${resetLabel}</small>`:'' }
  </div>`;
}
function quotaHTML() {
  const accounts = chosenAccounts();
  return `<div class="q-page">
    <div class="between wrap q-toolbar">
      <div class="row wrap"><h3>Sub2API</h3><span class="q-sample">离线示例</span>
        <span class="q-count">已选 ${accounts.length} / ${db.accounts.length} 个账号</span></div>
      <button class="btn small" onclick="quotaRefresh(this)" ${accounts.length ? '' : 'disabled'}>${icon('refresh-cw',14)}模拟刷新</button>
    </div>
    ${accounts.map(a => `<article class="q-card">
      <div class="q-heading row wrap">${quotaIdentity(a)}
        <small class="muted">采样${a.id===6?'时间约为':'于'} ${fullDate(a.sampledAt)}:${pad(new Date(a.sampledAt).getSeconds())}</small>
      </div>
      <div class="q-windows">${a.windows.map(w=>quotaWindow(w,a.sampledAt)).join('')}</div>
    </article>`).join('') || `<div class="q-card empty">${icon('gauge',30)}暂未选择监控账号<button class="btn" onclick="selectAccounts()">选择账号</button></div>`}
    <div class="row q-explain">${icon('info',15)}<span>数据来自截图，未连接实时服务。重置时间按采样时的倒计时估算，使用本地时间显示。</span></div>
  </div>`;
}
function quotaRefresh(btn) {
  btn.disabled = true;
  btn.classList.add('q-busy');
  setTimeout(() => {
    if (!btn.isConnected) return;
    btn.disabled = false;
    btn.classList.remove('q-busy');
    toast('模拟刷新完成，示例额度和采样时间保持不变');
  }, 550);
}
function selectAccounts() {
  const rows = db.accounts.map(a => `<label class="row q-choice">
    ${quotaIdentity(a)}
    <input name="account" type="checkbox" value="${a.id}" ${db.selectedAccounts.includes(a.id) ? 'checked' : ''}>
  </label>`).join('');
  modal('quota-accounts', '选择监控账号', `
    <div class="between q-pick-head">
      <span>同步显示在侧栏和额度页</span>
      <div class="row">
        <button type="button" class="text-btn" onclick="quotaToggleAll(true)">全选</button>
        <button type="button" class="text-btn" onclick="quotaToggleAll(false)">清空</button>
      </div>
    </div>${rows}`, okButtons('保存选择'), '', 'saveQuotaSelection(this)');
}
function quotaToggleAll(checked) {
  $('overlay').querySelectorAll('.q-choice input').forEach(box => box.checked = checked);
}
function saveQuotaSelection(form) {
  const ids = new FormData(form).getAll('account').map(Number);
  db.selectedAccounts = [...new Set([...db.selectedAccounts, ...ids])].filter(id => ids.includes(id));
  changed(ids.length ? '已选择 ' + ids.length + ' 个账号' : '已清空监控账号');
}
