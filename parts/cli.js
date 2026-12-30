// 仅解析 Worklog 命令。共享页面的数据模型，不访问操作系统的 shell。
function simulateCLI(line) {
  const fail = (message, code = 'INVALID_ARGUMENT') => {
    throw Object.assign(new Error(message), {cliCode: code});
  };
  const usage = {
    task: 'list [--status active|all|todo|doing|done] [--priority P1] [--project 名称] [--due today|overdue|日期] [--query 文字] | show ID | add --title 标题 [--description 说明] [--priority P1] [--status doing] [--project 名称] [--progress 30] [--due 2026-12-31T18:00] | update ID 同前 | done ID | reopen ID | delete ID --yes',
    log: 'list [--task ID] [--date YYYY-MM-DD] [--query 文字] | show ID | add --text 正文 [--task ID] | update ID [--text 正文] [--task ID] [--completed true|false] | delete ID --yes',
    note: 'list [--query 文字] [--pinned true|false] | show ID | add [--title 标题] [--text 正文] [--pinned true|false] [--color yellow|green|blue|pink|purple] | update ID 同前 | to-task ID [--title 标题] | delete ID --yes',
    timer: 'list [--task ID] [--status running|paused|finished] | show ID | add [--title 标题] (--seconds 600 | --at 2026-12-31T18:00) [--task ID] [--tone dawn|brook|sky|none] | update ID [--title 标题] [--task ID] [--seconds 600 | --at 时间] [--tone 铃声] | pause ID | resume ID | snooze ID | dismiss ID | delete ID --yes',
    quota: 'list [--all] | show ID | select ID,ID | select --clear | refresh（仅示例）',
    config: 'get [priority|autoLog|sound|notify] | set priority P2 | set autoLog|sound|notify true|false'
  };
  function split(source) {
    if (typeof source !== 'string') fail('请传入一行命令');
    const words = [];
    let part = '', quote = '', started = false;
    for (let i = 0; i < source.length; i++) {
      const c = source[i];
      if (quote) {
        if (c === quote) quote = '';
        else if (c === '\\' && source[i + 1] === quote) part += source[++i];
        else part += c;
      } else if (c === '"' || c === "'") {
        quote = c;
        started = true;
      } else if (/\s/.test(c)) {
        if (started) words.push(part);
        started = false;
        part = '';
      } else {
        part += c;
        started = true;
      }
    }
    if (quote) fail('引号未闭合');
    if (started) words.push(part);
    return words;
  }

  function execute() {
    const words = split(line), args = [], opt = Object.create(null);
    for (let i = 0; i < words.length; i++) {
      const w = words[i];
      if (!w.startsWith('--')) { args.push(w); continue; }
      const eq = w.indexOf('=');
      const key = w.slice(2, eq < 0 ? undefined : eq);
      if (!key || key in opt) fail('无效或重复的选项 ' + w);
      if (['json', 'help', 'yes', 'all', 'clear'].includes(key)) {
        if (eq >= 0) fail('--' + key + ' 不接受值');
        opt[key] = true;
      } else {
        if (eq < 0 && (i + 1 === words.length || words[i + 1].startsWith('--'))) fail(w + ' 需要值');
        opt[key] = eq < 0 ? words[++i] : w.slice(eq + 1);
      }
    }
    if (args[0] === 'worklog') args.shift();
    const [group, action, id, value] = args;
    if (group === 'help' || (!group && opt.help)) return usage;
    if (!Object.hasOwn(usage, group)) fail('请使用 worklog --help 查看可用命令');
    if (opt.help || action === 'help' || !action) return usage[group];
    const check = (n, allowed = '') => {
      if (args.length !== n) fail('参数数量不符。用法：' + usage[group]);
      for (const k of Object.keys(opt)) {
        if (k !== 'json' && !allowed.split(' ').includes(k)) fail('不支持选项 --' + k);
      }
    };
    const oneOf = (v, choices, key) => {
      if (!choices.includes(v)) fail(key + ' 可选值为 ' + choices.join(', '));
      return v;
    };
    const bool = v => oneOf(v, ['true', 'false'], '布尔值') === 'true';
    const priority = v => oneOf(v, ['P0', 'P1', 'P2', 'P3'], 'priority');
    const statuses = Object.keys(stateNames);
    if (group === 'config') {
      if (action === 'get' && args.length === 2) { check(2); return {...db.config}; }
      if (!['set', 'get'].includes(action)) fail(usage.config);
      check(action === 'set' ? 4 : 3);
      oneOf(id, ['priority', 'autoLog', 'sound', 'notify'], '配置项');
      if (action === 'set') db.config[id] = id === 'priority' ? priority(value) : bool(value);
      return {[id]: db.config[id]};
    }
    if (group === 'quota') {
      const view = ({id, name, sampledAt, platform, windows}) => ({
        id, name, sampledAt, platform, windows:windows.map(({label, used, resetAt}) => ({label, used, resetAt}))
      });
      const account = input => {
        const row = db.accounts.find(x => String(x.id) === input);
        if (!row) fail('未找到账号 ' + input, 'NOT_FOUND');
        return row;
      };
      const selected = () => db.selectedAccounts.map(id => view(account(String(id))));
      if (action === 'list') {
        check(2, 'all');
        return opt.all ? db.accounts.map(view) : selected();
      }
      if (action === 'show') { check(3); return view(account(id)); }
      if (action === 'select') {
        check(opt.clear ? 2 : 3, 'clear');
        const ids = opt.clear ? [] : id.split(',').map(k => account(k).id);
        if (new Set(ids).size !== ids.length) fail('账号 ID 不可重复');
        db.selectedAccounts = ids;
        return selected();
      }
      if (action === 'refresh') {
        check(2);
        return {demo:true, refreshed:false, message:'原型只展示示例数据，未请求实时配额。', accounts:selected()};
      }
      fail(usage.quota);
    }
    const localDay = time => {
      const d = new Date(time);
      return new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 10);
    };
    const date = (v, dayOnly = false) => {
      const ok = dayOnly ? /^\d{4}-\d\d-\d\d$/.test(v) : /^\d{4}-\d\d-\d\dT([01]\d|2[0-3]):[0-5]\d$/.test(v);
      const d = new Date(dayOnly ? v + 'T00:00' : v);
      if (!ok || isNaN(+d) || localDay(d) !== v.slice(0, 10)) {
        fail('无效的本地日期，应为 ' + (dayOnly ? 'YYYY-MM-DD' : 'YYYY-MM-DDTHH:mm'));
      }
      return v;
    };
    const now = Date.now(), items = db[group + 's'];
    if (opt.task && !db.tasks.some(t => t.id === opt.task)) fail('未找到关联任务 ' + opt.task, 'NOT_FOUND');
    if ('priority' in opt) priority(opt.priority);
    if (action === 'list') {
      check(2, {task:'status priority project query due', log:'task query date', note:'query pinned', timer:'task status'}[group]);
      if (group === 'task') {
        opt.status = oneOf(opt.status ?? 'active', [...statuses, 'active', 'all'], 'status');
        if ('due' in opt && !['today', 'overdue'].includes(opt.due)) date(opt.due, true);
      }
      if (group === 'timer' && 'status' in opt) oneOf(opt.status, ['running', 'paused', 'finished'], 'status');
      if ('pinned' in opt) opt.pinned = bool(opt.pinned);
      if ('date' in opt) date(opt.date, true);
      return items.filter(x => {
        if (opt.status === 'active' ? x.status === 'done' : opt.status && opt.status !== 'all' && x.status !== opt.status) return false;
        if (['priority', 'project', 'pinned'].some(k => k in opt && x[k] !== opt[k])) return false;
        if ('task' in opt && x.taskId !== opt.task) return false;
        if (opt.date && localDay(x.createdAt) !== opt.date) return false;
        if (opt.due === 'overdue') {
          if (!x.due || x.status === 'done' || +new Date(x.due) >= now) return false;
        } else if (opt.due && x.due?.slice(0, 10) !== (opt.due === 'today' ? localDay(now) : opt.due)) return false;
        return !opt.query || [x.title, x.description, x.project, x.text].join(' ').toLowerCase().includes(opt.query.toLowerCase());
      });
    }

    const actions = ['add', 'update', 'show', 'delete'];
    if (group === 'task') actions.push('done', 'reopen');
    if (group === 'timer') actions.push('pause', 'resume', 'snooze', 'dismiss');
    if (group === 'note') actions.push('to-task');
    oneOf(action, actions, group);
    const creating = action === 'add';
    if (!creating && !id) fail('请指定记录 ID');
    const current = creating ? null : items.find(x => x.id === id);
    if (!creating && !current) fail('未找到记录 ' + id, 'NOT_FOUND');
    if (action === 'show') { check(3); return current; }
    if (action === 'delete') {
      check(3, 'yes');
      if (!opt.yes) fail('删除需要 --yes', 'CONFIRM_REQUIRED');
      if (group === 'task') deleteTask(id);
      else items.splice(items.indexOf(current), 1);
      return {deleted: id};
    }
    if (action === 'done' || action === 'reopen') {
      check(3);
      const done = action === 'done';
      if ((current.status === 'done') === done) return current;
      return saveTask(done ? {id, status:'done', progress:100} : {
        id, status:current.prevStatus || 'todo', progress:current.prevProgress ?? 0
      });
    }
    if (action === 'to-task') {
      check(3, 'title');
      const title = opt.title?.trim() || current.title.trim() || current.text.trim().split('\n')[0].slice(0, 80);
      if (!title) fail('请填写 --title');
      return saveTask({title, description:current.text});
    }
    if (action === 'snooze' || action === 'dismiss') {
      check(3);
      if (current.status !== 'finished') fail('提醒尚未到期', 'INVALID_STATE');
      if (action === 'dismiss') { current.notice = false; return current; }
      if (!current.notice) fail('提醒已经处理', 'INVALID_STATE');
      const next = {...current, id:newId('R'), mode:'countdown', tone:timerTone(current), snoozedAlarm:isAlarmNotice(current), duration:300000, remaining:300000,
        endAt:now+300000, createdAt:now, finishedAt:0, status:'running', notice:false};
      current.notice = false;
      items.unshift(next);
      return next;
    }
    if (action === 'pause' || action === 'resume') {
      check(3);
      if (current.mode !== 'countdown' || current.status === 'finished') fail('仅未结束的倒计时可暂停或恢复', 'INVALID_STATE');
      if (action === 'pause' && current.status === 'running') {
        if (current.endAt <= now) fail('倒计时已到期', 'INVALID_STATE');
        Object.assign(current, {remaining:current.endAt - now, endAt:0, status:'paused'});
      } else if (action === 'resume' && current.status === 'paused') {
        Object.assign(current, {endAt:now + current.remaining, status:'running'});
      }
      return current;
    }

    const fields = {
      task:'title description project priority status progress due',
      log:creating?'task text':'task text completed', note:'title text color pinned', timer:'title task seconds at tone'
    };
    check(creating ? 2 : 3, fields[group]);
    if (!creating && !Object.keys(opt).some(k => k !== 'json')) fail('请指定要修改的字段');
    delete opt.json;
    const required = (v, field) => v?.trim() || fail('请填写 ' + field);
    if (group === 'task') {
      if ('title' in opt || creating) opt.title = required(opt.title, '--title');
      if ('status' in opt) oneOf(opt.status, statuses, 'status');
      if (opt.due) date(opt.due);
      if ('progress' in opt) {
        if (!/^\d+$/.test(opt.progress) || +opt.progress > 100) fail('进度必须是 0 到 100 的整数');
        opt.progress = +opt.progress;
      }
      return saveTask(creating ? {...opt} : {id, ...opt});
    }
    if (group === 'log') {
      if ('text' in opt || creating) opt.text = required(opt.text, '--text');
      if (creating) return addLog(opt.text, opt.task || '');
      const taskId = opt.task ?? current.taskId;
      if ('completed' in opt && (!taskId || current.kind !== 'manual')) fail('仅能标记关联任务的手动进展');
      const completed = 'completed' in opt ? bool(opt.completed) : !!taskId && current.completed;
      return Object.assign(current, {text:opt.text ?? current.text, taskId, completed, updatedAt:now});
    }
    if (group === 'note') {
      const note = {title:'', text:'', color:'yellow', pinned:false, ...current, ...opt, updatedAt:now};
      if (!note.title.trim() && !note.text.trim()) fail('请填写 --title 或 --text');
      if ('pinned' in opt) note.pinned = bool(opt.pinned);
      oneOf(note.color, ['yellow', 'green', 'blue', 'pink', 'purple'], 'color');
      if (!creating) return Object.assign(current, note);
      Object.assign(note, {id:newId('N'), createdAt:now});
      db.notes.unshift(note);
      return note;
    }
    const taskId = opt.task ?? current?.taskId ?? '';
    const title = (opt.title ?? current?.title)?.trim() || db.tasks.find(t => t.id === taskId)?.title ||
      (('at' in opt || current?.mode === 'alarm') ? '闹钟' : '倒计时');
    const timer = {...current, title, taskId};
    if ('seconds' in opt && 'at' in opt) fail('--seconds 与 --at 只能选一个');
    if (creating || 'seconds' in opt || 'at' in opt) {
      const alarm = 'at' in opt;
      if (!alarm && (!/^\d+$/.test(opt.seconds) || +opt.seconds < 1 || +opt.seconds > 359999)) fail('请使用 --seconds 指定 1 到 359999 的整数秒，或用 --at 指定提醒时间');
      const endAt = alarm ? +new Date(date(opt.at)) : now + opt.seconds * 1000;
      if (endAt <= now) fail('提醒时间必须晚于当前时间');
      Object.assign(timer, {mode:alarm ? 'alarm' : 'countdown', endAt, remaining:endAt-now, duration:endAt-now,
        status:'running', finishedAt:0, notice:false, snoozedAlarm:false});
    }
    timer.tone='tone' in opt ? oneOf(opt.tone,Object.keys(timerTones),'tone') : timerTone(timer);
    if (!creating) return Object.assign(current, timer);
    Object.assign(timer, {id:newId('R'), createdAt:now});
    db.timers.unshift(timer);
    return timer;
  }
  try {
    const data=execute();
    if (typeof miniClock !== 'undefined') miniClock.afterCommand();
    return {ok:true, data};
  } catch (err) {
    return {ok:false, error:{code:err.cliCode || 'INTERNAL_ERROR', message:err.cliCode ? err.message : '命令执行失败，请检查原型数据'}};
  }
}
