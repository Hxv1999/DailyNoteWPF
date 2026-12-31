/* 每日速记 Web 版主逻辑 */
(function () {
  'use strict';

  var $ = function (id) { return document.getElementById(id); };
  var AN = window.AutoNumber;

  var state = {
    dates: [],
    keys: [],
    current: '',
    settings: null,
    dirty: false,
    saveTimer: null,
    composing: false,
    lastUpdated: '',
    syncTimer: null,
    applyingRemote: false,
    ctxLink: null,
    ctxRange: null,
    confirmCb: null,
    // 便签模式：currentStickyId 非空时编辑区显示便签内容，否则显示某天笔记
    currentStickyId: null,
    rememberedStickyId: '',
    stickyView: 'list',
    stickies: [],
    lastStickiesUpdated: '',
    // 待办模式（独立页面）：多个待办页、完成框、提醒
    todos: [],
    lastTodosUpdated: '',
    currentTodoId: null,
    todoSaveTimer: null,
    todoAlerted: {},
    todoRemindCtx: null,
    todoAudioCtx: null,
    calMonth: null,
    // 单独加密状态
    noteLocked: false,
    noteUnlocked: false,
    notePassword: null,
    notePasswords: {},
    stickyPasswords: {},
    // 离开某篇速记/便签（或页面切到后台）的时刻：超过「离开后自动锁定」时长后清除口令缓存
    noteLeftAt: {},
    stickyLeftAt: {},
    settingsGroup: null,
    appLocked: false,
    promptCb: null,
    promptValidate: null,
    activeAudio: null,
    // 手机端底部导航当前页：notes / dates / stickies / todos
    mtab: 'notes',
    // 自定义撤销栈：contenteditable 的原生 undo 会被 renumberEditor/自动链接的 DOM 改写破坏
    undoStack: [],
    undoPos: -1,
    undoTimer: null,
    applyingUndo: false,
    // 最近一次加载/保存的编辑器内容签名（加密态 + HTML + 文本），未变化时自动保存跳过
    savedSig: ''
  };

  var PAPER_COLORS = {
    '经典':   { light: '#fffdf5', dark: '#1E201C' },
    '奶油白': { light: '#fffcf2', dark: '#201E19' },
    '米杏色': { light: '#fdf6ec', dark: '#221C18' },
    '樱花粉': { light: '#fff5f5', dark: '#221B1D' },
    '薄荷绿': { light: '#f3faf6', dark: '#18231E' },
    '雾霾蓝': { light: '#f4f8fd', dark: '#1A2028' },
    '薰衣草': { light: '#f8f5fd', dark: '#1E1B26' },
    '浅灰纸': { light: '#f7f7f5', dark: '#1E2021' }
  };

  // ---------- 工具 ----------
  function todayStr() {
    var d = new Date();
    return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
  }
  var API_BASE = (function () {
    // 兼容正式包 /app/dailynote 与测试包 /app/dailynote-cs（以及任意未来包名）：
    // 只要 URL 挂在 /app/<应用名>/ 下，就带上该前缀请求，网关才能正确转发到本应用后端。
    var m = location.pathname.match(/^(\/app\/[^/]+)(?:\/|$)/);
    return m ? m[1] : '';
  })();
  function showLogin() {
    if (document.getElementById('dnLoginMask')) return;
    var mask = document.createElement('div');
    mask.id = 'dnLoginMask';
    mask.style.cssText = 'position:fixed;inset:0;z-index:99999;display:flex;align-items:center;justify-content:center;background:rgba(20,30,45,.45)';
    mask.innerHTML = '<div style="width:min(92vw,340px);background:#fff;color:#1f2d3d;border-radius:16px;padding:24px;box-shadow:0 12px 36px rgba(0,0,0,.2);font-family:system-ui,sans-serif">' +
      '<div style="font-size:18px;font-weight:600;margin-bottom:8px">每日速记 · 访问验证</div>' +
      '<div style="font-size:12px;color:#64748b;line-height:1.6;margin-bottom:14px">请输入访问密钥（数据目录 access_token.txt 或 NOTE_ACCESS_TOKEN）</div>' +
      // 关闭浏览器自动填充：不写 name、autocomplete=new-password、初始 readonly（用户交互后才可输入），
      // 避免飞牛 App 内嵌浏览器把保存的账号 / 用户名自动填进访问密钥框。
      '<input id="dnLoginToken" type="password" autocomplete="new-password" autocorrect="off" autocapitalize="off" spellcheck="false" data-lpignore="true" data-form-type="other" readonly placeholder="访问密钥" style="width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #d8e1ec;border-radius:9px;font-size:14px">' +
      '<button id="dnLoginBtn" type="button" style="width:100%;margin-top:12px;padding:10px;border:0;border-radius:9px;background:#4b7ec4;color:#fff;font-size:14px;font-weight:600;cursor:pointer">进入</button>' +
      '<div id="dnLoginErr" style="min-height:16px;margin-top:8px;font-size:12px;color:#d64545"></div></div>';
    document.body.appendChild(mask);
    function submit() {
      var v = document.getElementById('dnLoginToken').value.trim();
      var err = document.getElementById('dnLoginErr');
      if (!v) { err.textContent = '请输入访问密钥'; return; }
      err.textContent = '';
      fetch(API_BASE + '/api/login', {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ token: v })
      }).then(function (r) { return r.json(); }).then(function (d) {
        if (d && d.ok) location.reload();
        else err.textContent = '访问密钥不正确';
      }).catch(function () { err.textContent = '请求失败，请重试'; });
    }
    document.getElementById('dnLoginBtn').onclick = submit;
    var tokenInput = document.getElementById('dnLoginToken');
    function unlockTokenInput() {
      if (tokenInput.hasAttribute('readonly')) tokenInput.removeAttribute('readonly');
    }
    ['focus', 'click', 'touchstart', 'keydown'].forEach(function (ev) {
      tokenInput.addEventListener(ev, unlockTokenInput, { passive: true });
    });
    tokenInput.onkeydown = function (e) { if (e.key === 'Enter') submit(); };
    // 桌面端（无触摸）自动聚焦；移动端等用户点一下再解锁并弹出键盘
    if (!('ontouchstart' in window)) setTimeout(function () { unlockTokenInput(); tokenInput.focus(); }, 60);
  }
  function api(path, opts) {
    return fetch(API_BASE + path, opts).then(function (r) {
      if (r.status === 401) { showLogin(); throw new Error('unauthorized'); }
      return r.json();
    });
  }
  function post(path, obj) {
    return api(path, {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(obj)
    });
  }
  function toast(msg) {
    var t = $('toast');
    t.textContent = msg; t.style.display = 'block';
    clearTimeout(t._timer);
    t._timer = setTimeout(function () { t.style.display = 'none'; }, 2200);
  }
  function escapeHtml(s) {
    return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  }
  // 本地时间 ISO（yyyy-MM-ddTHH:mm:ss，与 Windows 端一致）：原先用 toISOString 得到 UTC，
  // 会让卡片时间差 8 小时、且和 Windows 写入的时间戳没法比较新旧。
  function localIso(d) {
    d = d || new Date();
    function p(n) { return n < 10 ? '0' + n : '' + n; }
    return d.getFullYear() + '-' + p(d.getMonth() + 1) + '-' + p(d.getDate()) + 'T' + p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds());
  }
  function isDark() {
    var m = state.settings ? state.settings.theme : 'light';
    if (m === 'system') return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
    return m === 'dark';
  }
  function rules() { return state.settings ? state.settings.rules : AN.DEFAULT_RULES(); }

  // ---------- 通用中文输入 / 密码弹窗 ----------
  function askPrompt(opts, cb) {
    opts = opts || {};
    $('promptTitle').textContent = opts.title || '输入';
    $('promptLabel').textContent = opts.label || '';
    $('promptInput').type = opts.password ? 'password' : 'text';
    $('promptInput').value = opts.value || '';
    $('promptInput').placeholder = opts.placeholder || '';
    $('promptInput').setAttribute('autocomplete', opts.password ? 'new-password' : 'off');
    // 密码场景给一个随机 name，避免浏览器按表单字段猜测并自动填充已保存的账号 / 密码
    $('promptInput').setAttribute('name', opts.password ? ('dn_secret_' + Math.random().toString(36).slice(2)) : '');
    $('promptOk').textContent = opts.okText || '确定';
    $('promptCancel').textContent = opts.cancelText || '取消';
    $('promptErr').textContent = '';
    state.promptCb = cb || null;
    state.promptValidate = opts.validate || null;
    $('promptPanel').style.display = 'flex';
    setTimeout(function () { try { $('promptInput').focus(); $('promptInput').select(); } catch (e) { } }, 30);
  }
  function closePrompt(value) {
    $('promptPanel').style.display = 'none';
    var cb = state.promptCb;
    state.promptCb = null;
    state.promptValidate = null;
    if (cb) cb(value);
  }
  function submitPrompt() {
    var v = $('promptInput').value;
    if (state.promptValidate) {
      var err = state.promptValidate(v);
      if (err) { $('promptErr').textContent = err; return; }
    }
    closePrompt(v);
  }
  function askNewPassword(title, cb) {
    askPrompt({ title: title, label: '请输入密码（至少 4 位）', password: true, placeholder: '输入密码' }, function (p1) {
      if (p1 === null) { cb(null); return; }
      if (!p1 || p1.length < 4) { toast('密码至少需要 4 位'); cb(null); return; }
      askPrompt({ title: title, label: '请再次输入密码确认', password: true, placeholder: '再次输入密码',
        validate: function (p2) { return p2 !== p1 ? '两次输入的密码不一致' : ''; } }, function (p2) {
          cb(p2 === null ? null : p1);
        });
    });
  }
  // 删除加密项时循环校验密码，直到输入正确或取消
  function askPasswordVerify(title, label, verify, cb) {
    askPassword(title, label, function (pwd) {
      if (pwd === null) { cb(null); return; }
      var ok = false;
      try { ok = !!verify(pwd); } catch (e) { ok = false; }
      if (!ok) { toast('密码错误，请重试'); askPasswordVerify(title, label, verify, cb); return; }
      cb(pwd);
    });
  }

  function askPassword(title, label, cb) {
    askPrompt({ title: title, label: label || '请输入密码解锁', password: true, placeholder: '输入密码' }, function (v) {
      cb(v === null ? null : v);
    });
  }
  // ---------- 单独加密（与 Windows 端 DNENC1 格式互通） ----------
  function encryptItem(password, html, text) {
    return window.DNCrypto.encryptText(password, JSON.stringify({ html: html || '', text: text || '' }));
  }
  function decryptItem(password, cipher) {
    var raw = window.DNCrypto.decryptText(password, cipher);
    var obj = JSON.parse(raw);
    return { html: obj.html || '', text: obj.text || '' };
  }
  // ---------- 离开后自动锁定（设置项 autolock_minutes，最小 1 分钟，默认 5 分钟） ----------
  function autoLockMs() {
    var m = state.settings ? parseInt(state.settings.autolock_minutes, 10) : 5;
    if (!m || m < 1) m = 5;
    return m * 60000;
  }
  function relockNoteView() {
    if (!state.current) return;
    state.noteLocked = true;
    state.noteUnlocked = false;
    state.notePassword = null;
    delete state.notePasswords[state.current];
    delete state.noteLeftAt[state.current];
    state.dirty = false;
    setEditorLocked('🔒 这篇速记已单独加密，点击右上角「🔒 解锁」输入密码查看');
    $('charCount').textContent = '已加密';
    updateLockBtn();
  }
  function relockStickyView() {
    var st = currentSticky();
    if (!st) return;
    delete state.stickyPasswords[st.id];
    delete state.stickyLeftAt[st.id];
    showLockedSticky(st);
  }
  // 清理已离开超过自动锁定时长的口令缓存；若当前正在显示该加密项则切回锁定占位
  function pruneItemPasswords() {
    var now = Date.now(), ttl = autoLockMs();
    Object.keys(state.noteLeftAt).forEach(function (k) {
      if (now - state.noteLeftAt[k] >= ttl) {
        delete state.noteLeftAt[k];
        delete state.notePasswords[k];
        if (!state.currentStickyId && state.current === k && state.noteUnlocked) relockNoteView();
      }
    });
    Object.keys(state.stickyLeftAt).forEach(function (k) {
      if (now - state.stickyLeftAt[k] >= ttl) {
        delete state.stickyLeftAt[k];
        delete state.stickyPasswords[k];
        if (state.currentStickyId === k) relockStickyView();
      }
    });
  }
  // 记录「离开」当前已解锁的速记/便签（切换内容、切到后台、页面隐藏时调用）
  function markCurrentLeft() {
    var now = Date.now();
    if (state.currentStickyId) {
      if (state.stickyPasswords[state.currentStickyId] && !state.stickyLeftAt[state.currentStickyId])
        state.stickyLeftAt[state.currentStickyId] = now;
    } else if (state.current) {
      if (state.notePasswords[state.current] && !state.noteLeftAt[state.current])
        state.noteLeftAt[state.current] = now;
    }
    pruneItemPasswords();
  }
  // 从后台回到页面：未超时则恢复活动状态（免密），超时则保持锁定占位
  function resumeFromAway() {
    var now = Date.now(), ttl = autoLockMs();
    pruneItemPasswords();
    if (state.currentStickyId) {
      var left = state.stickyLeftAt[state.currentStickyId];
      if (left && now - left >= ttl) { relockStickyView(); }
      else if (left) delete state.stickyLeftAt[state.currentStickyId];
    } else if (state.current) {
      var left2 = state.noteLeftAt[state.current];
      if (left2 && now - left2 >= ttl) { if (state.noteUnlocked) relockNoteView(); }
      else if (left2) delete state.noteLeftAt[state.current];
    }
  }
  function setEditorLocked(htmlMsg) {
    var ed = $('editor');
    ed.innerHTML = '<p class="locked-placeholder">' + escapeHtml(htmlMsg) + '</p>';
    ed.setAttribute('contenteditable', 'false');
    state.savedSig = '';
    if ($('saveState')) $('saveState').textContent = '已加密';
    updateLockBtn();
  }
  function setEditorEditable() {
    $('editor').setAttribute('contenteditable', 'true');
  }
  function updateLockBtn() {
    var btn = $('noteLockBtn');
    if (!btn) return;
    var isSticky = !!state.currentStickyId;
    var locked = false, unlocked = false;
    if (isSticky) {
      var st = null;
      state.stickies.forEach(function (x) { if (x.id === state.currentStickyId) st = x; });
      locked = !!(st && st.locked);
      unlocked = !!(st && state.stickyPasswords[st.id]);
    } else {
      locked = !!state.noteLocked;
      unlocked = !!state.noteUnlocked;
    }
    if (!locked) btn.textContent = '🔒 加密';
    else if (unlocked) btn.textContent = '🔓 取消加密';
    else btn.textContent = '🔒 解锁';
    btn.title = !locked ? '给当前内容单独加密' : (unlocked ? '移除加密' : '输入密码解锁');
  }
  // ---------- 应用锁遮罩 ----------
  function showAppLock() {
    state.appLocked = true;
    $('appLockOverlay').style.display = 'flex';
    $('appLockInput').value = '';
    $('appLockErr').textContent = '';
    var dark = isDark();
    $('appLockLogo').src = dark ? 'favicon_dark.png' : 'favicon.png';
    setTimeout(function () { try { $('appLockInput').focus(); } catch (e) { } }, 50);
  }
  function hideAppLock() {
    state.appLocked = false;
    $('appLockOverlay').style.display = 'none';
  }
  function tryAppUnlock() {
    var s = state.settings || {};
    var pin = $('appLockInput').value;
    if (!pin) { $('appLockErr').textContent = '请输入 PIN 码'; return; }
    var hash = window.DNCrypto.sha256Hex((s.app_lock_salt || '') + ':' + pin);
    if (hash === s.app_lock_hash) { hideAppLock(); }
    else { $('appLockErr').textContent = 'PIN 码不正确'; $('appLockInput').select(); }
  }
  function setAppPinFlow() {
    askPrompt({ title: '设置应用锁 PIN', label: '请输入 4-8 位数字 PIN 码', password: true, placeholder: 'PIN 码',
      validate: function (v) { return /^\d{4,8}$/.test(v) ? '' : 'PIN 码需为 4-8 位数字'; } }, function (p1) {
        if (p1 === null) return;
        askPrompt({ title: '确认 PIN 码', label: '请再次输入 PIN 码', password: true, placeholder: '再次输入 PIN 码',
          validate: function (v) { return v !== p1 ? '两次输入的 PIN 不一致' : ''; } }, function (p2) {
            if (p2 === null) return;
            var salt = window.DNCrypto.sha256Hex(String(Date.now()) + Math.random()).slice(0, 16);
            state.settings.app_lock_salt = salt;
            state.settings.app_lock_hash = window.DNCrypto.sha256Hex(salt + ':' + p1);
            state.settings.app_lock_enabled = true;
            post('/api/settings', state.settings).then(function () {
              applyTheme();
              // 设置好 PIN 立即关闭设置页并弹出锁屏界面，不用手动关设置
              closeSettings(true);
              showAppLock();
              toast('PIN 码已设置，应用已锁定');
            });
          });
      });
  }

  // ---------- 主题 ----------
  // 桌面端写入的 HTML 会为每段文字带内联 color:#1F2D3D；深色纸张下会变成深字深底。
  // 这里只清理「默认深色墨迹」（暗色低饱和），保留用户主动选的红/蓝等彩色文字。
  function parseInkRgb(s) {
    if (!s) return null;
    s = String(s).trim().toLowerCase();
    var m = /^#([0-9a-f]{3}|[0-9a-f]{6})$/.exec(s);
    if (m) {
      var h = m[1];
      if (h.length === 3) h = h[0] + h[0] + h[1] + h[1] + h[2] + h[2];
      return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16)];
    }
    m = /^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/.exec(s);
    if (m) return [+m[1], +m[2], +m[3]];
    return null;
  }
  function isDefaultDarkInk(s) {
    var c = parseInkRgb(s);
    if (!c) return false;
    var mx = Math.max(c[0], c[1], c[2]), mn = Math.min(c[0], c[1], c[2]);
    return mx < 100 && (mx - mn) < 60;
  }
  function normalizeEditorInk() {
    var root = $('editor');
    if (!root) return;
    var nodes = [root].concat(Array.prototype.slice.call(root.querySelectorAll('*')));
    nodes.forEach(function (el) {
      var col = el.style && el.style.color;
      if (col && isDefaultDarkInk(col)) el.style.color = '';
      if (el.hasAttribute && el.hasAttribute('color') && isDefaultDarkInk(el.getAttribute('color'))) {
        el.removeAttribute('color');
      }
    });
  }
  function setEditorHtml(html) {
    $('editor').innerHTML = html || '';
    normalizeEditorInk();
    renderAllAudioBars();
  }
  // 保存/撤销快照用：音频条只保留带 data-src/data-name 的空 span，去掉播放按钮/滑块等界面元素，
  // 这样 Windows 端解析 HTML 时更干净，两端互换也不会把 UI 当正文存进去。
  function cleanEditorHtml() {
    var clone = $('editor').cloneNode(true);
    Array.prototype.forEach.call(clone.querySelectorAll('.dn-audio'), function (el) { el.innerHTML = ''; });
    // 表格仅保留结构与内容，不把选中高亮/拖选态存进文件
    Array.prototype.forEach.call(clone.querySelectorAll('td, th'), function (el) {
      el.classList.remove('cell-sel', 'cell-active');
      if (!el.childNodes.length || (!el.textContent && !el.querySelector('img, .dn-audio, br'))) el.innerHTML = '<br>';
    });
    Array.prototype.forEach.call(clone.querySelectorAll('table'), function (el) {
      el.classList.remove('cell-drag');
    });
    return clone.innerHTML;
  }
  function applyTheme() {
    var dark = isDark();
    document.body.classList.toggle('dark', dark);
    if (dark) normalizeEditorInk();
    var pc = (state.settings && state.settings.paper_color) || '经典';
    var colors = PAPER_COLORS[pc] || PAPER_COLORS['经典'];
    $('editor').style.background = dark ? colors.dark : colors.light;
    $('themeBtn').textContent = dark ? '☀️' : '🌙';
    // 手机浏览器顶栏颜色与页面背景融合
    var meta = $('metaThemeColor');
    if (meta) meta.setAttribute('content', dark ? '#1a1f26' : '#f9fbfd');
    // 应用图标：默认跟随主题（深色模式使用深色图标），也可在设置中固定浅色/深色
    var iconStyle = (state.settings && state.settings.icon_style) || 'auto';
    var iconSrc = (iconStyle === 'dark' || (iconStyle === 'auto' && dark)) ? 'favicon_dark.png' : 'favicon.png';
    var logo = $('brandLogo');
    if (logo && logo.getAttribute('src') !== iconSrc) logo.setAttribute('src', iconSrc);
    var favLink = $('faviconLink');
    if (favLink) favLink.setAttribute('href', iconSrc);
    // 设置面板分段按钮
    var mode = state.settings ? state.settings.theme : 'light';
    document.querySelectorAll('#themeSeg button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-v') === mode);
    });
    document.querySelectorAll('#iconSeg button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-v') === iconStyle);
    });
    var stStyle = (state.settings && state.settings.sticky_style) || 'list';
    document.querySelectorAll('#stickyStyleSeg button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-v') === stStyle);
    });
    var lockOn = !!(state.settings && state.settings.app_lock_enabled && state.settings.app_lock_hash);
    document.querySelectorAll('#lockSeg button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-v') === (lockOn ? 'on' : 'off'));
    });
    var lockNow = $('lockNowBtn');
    if (lockNow) lockNow.style.display = lockOn ? '' : 'none';
    var lockLogo = $('appLockLogo');
    if (lockLogo) lockLogo.src = dark ? 'favicon_dark.png' : 'favicon.png';
    var sel = $('paperColor');
    if (sel) sel.value = pc;
    // 默认字体：只作用于编辑器基础字体，正文里显式设置过字体的 span 不受影响
    var df = (state.settings && state.settings.default_font) || '';
    $('editor').style.fontFamily = df ? (df + ', sans-serif') : '';
    var dfSel = $('defaultFont');
    if (dfSel) dfSel.value = df;
  }

  // ---------- 日期列表 ----------
  function renderDates() {
    var list = $('dateList');
    list.innerHTML = '';
    filteredKeys().forEach(function (key) {
      var item = document.createElement('div');
      // 便签模式下不高亮任何日期，避免日期与便签同时出现选中态
      var isActive = !isTodoOpen() && !state.currentStickyId && key === state.current;
      item.className = 'date-item' + (isActive ? ' active' : '');
      item.setAttribute('data-date', key);
      var label = document.createElement('span');
      label.textContent = key;
      var prev = document.createElement('span');
      prev.className = 'preview';
      prev.textContent = key === todayStr() || key.indexOf(todayStr() + '-') === 0 ? '今天' : '';
      item.appendChild(label); item.appendChild(prev);
      item.addEventListener('click', function () {
        haptic(6);
        switchDate(key);
        if (isNarrow()) setMobileTab('notes');  // 竖屏选完日期自动收起
      });
      item.addEventListener('contextmenu', function (e) {
        e.preventDefault();
        showDateContextMenu(e.clientX, e.clientY, key);
      });
      list.appendChild(item);
    });
    $('dateCount').textContent = state.keys.length + ' 篇';
  }

  // 侧栏日期键：始终包含「今天」（哪怕今天还没写过内容），与 Windows 端一致；
  // 之前 state.keys 只取 /api/dates 的 keys，今天没文件时左侧列表看不到今天。
  function withTodayKeys(keys) {
    var arr = (keys || []).slice();
    var t = todayStr();
    var hasToday = arr.some(function (k) { return k === t || k.indexOf(t + '-') === 0; });
    if (!hasToday) arr.unshift(t);
    arr.sort(); arr.reverse();
    return arr;
  }

  function loadDates() {
    return api('/api/dates').then(function (r) {
      state.dates = r.dates || [];
      state.keys = withTodayKeys(r.keys || r.dates || []);
      if (state.dates.indexOf(todayStr()) < 0) state.dates.unshift(todayStr());
      state.dates.sort(); state.dates.reverse();
      fillYearFilter();
    });
  }

  // ---------- 年月快速筛选 ----------
  function fillYearFilter() {
    var sel = $('filterYear');
    if (!sel) return;
    var cur = sel.value || '0';
    var years = {};
    state.dates.forEach(function (d) { years[d.substring(0, 4)] = true; });
    var html = '<option value="0">全部年份</option>';
    Object.keys(years).sort().reverse().forEach(function (y) {
      html += '<option value="' + y + '">' + y + '年</option>';
    });
    sel.innerHTML = html;
    sel.value = years[cur] || cur === '0' ? cur : '0';
  }

  function filteredDates() {
    var y = $('filterYear') ? $('filterYear').value : '0';
    var m = $('filterMonth') ? $('filterMonth').value : '0';
    var day = $('filterDay') ? $('filterDay').value : '0';
    return state.dates.filter(function (d) {
      if (y !== '0' && d.substring(0, 4) !== y) return false;
      if (m !== '0' && d.substring(5, 7) !== String(m).padStart(2, '0')) return false;
      if (day !== '0' && d.substring(8, 10) !== String(day).padStart(2, '0')) return false;
      return true;
    });
  }

  // 日期列表按「笔记键」过滤：yyyy-MM-dd 与 yyyy-MM-dd-N 共用同一组年月日条件
  function filteredKeys() {
    var y = $('filterYear') ? $('filterYear').value : '0';
    var m = $('filterMonth') ? $('filterMonth').value : '0';
    var day = $('filterDay') ? $('filterDay').value : '0';
    return state.keys.filter(function (key) {
      if (y !== '0' && key.substring(0, 4) !== y) return false;
      if (m !== '0' && key.substring(5, 7) !== String(m).padStart(2, '0')) return false;
      if (day !== '0' && key.substring(8, 10) !== String(day).padStart(2, '0')) return false;
      return true;
    });
  }

  // 年月日筛选联动：列表即时过滤，日历跳到对应年月
  function onFilterChanged() {
    renderDates();
    var y = $('filterYear').value;
    var m = $('filterMonth').value;
    if (y !== '0' || m !== '0') {
      var base = (state.current || todayStr()).split('-');
      var yy = y !== '0' ? y : base[0];
      var mm = m !== '0' ? String(m).padStart(2, '0') : base[1];
      state.calMonth = yy + '-' + mm;
      renderCalendar();
    }
  }

  // ---------- 搜索 ----------
  function doSearch(q) {
    var box = $('searchResults');
    if (!box) return;
    q = (q || '').trim();
    if (!q) { box.style.display = 'none'; box.innerHTML = ''; return; }
    api('/api/search?q=' + encodeURIComponent(q)).then(function (r) {
      var hits = r.results || [];
      box.style.display = 'block';
      if (!hits.length) {
        box.innerHTML = '<div class="search-head">未找到匹配记录</div>';
        return;
      }
      var htmlOut = '<div class="search-head">找到 ' + hits.length + ' 天：</div>';
      hits.forEach(function (h) {
        htmlOut += '<div class="search-hit" data-date="' + h.date + '">'
          + '<div class="d">' + escapeHtml(h.date) + '</div>'
          + '<div class="s">' + escapeHtml(h.snippet || '') + '</div></div>';
      });
      box.innerHTML = htmlOut;
      Array.prototype.forEach.call(box.querySelectorAll('.search-hit'), function (el) {
        el.addEventListener('click', function () {
          switchDate(el.getAttribute('data-date'));
          if (isNarrow()) setMobileTab('notes');
        });
      });
    }).catch(function () { });
  }

  // ---------- 便签 ----------
  function loadStickies() {
    return api('/api/stickies').then(function (r) {
      state.stickies = r.stickies || [];
      state.lastStickiesUpdated = r.updated || '';
      renderStickyList();
    }).catch(function () { });
  }

  function renderStickyList() {
    var list = $('stickyList');
    if (!list) return;
    list.innerHTML = '';
    // 卡片风格仅在手机端（窄屏）生效；电脑宽屏始终保持原有经典列表风格
    var card = isNarrow() && !!(state.settings && state.settings.sticky_style === 'card');
    list.className = 'sticky-list' + (card ? ' card-style' : '');
    if ($('stickyCount')) $('stickyCount').textContent = state.stickies.length;
    var ordered = state.stickies.slice().sort(function (a, b) {
      return (b.pinned ? 1 : 0) - (a.pinned ? 1 : 0);
    });
    ordered.forEach(function (st, idx) {
      var item = document.createElement('div');
      var stickyActive = !isTodoOpen() && !!state.currentStickyId && st.id === state.currentStickyId;
      item.className = 'sticky-item' + (st.pinned ? ' pinned' : '') + (stickyActive ? ' active' : '') + (card ? ' card-item sc-' + (idx % 6) : '');
      var name = document.createElement('span');
      name.className = 'st-name';
      name.textContent = (st.locked ? '🔒 ' : '') + st.name;
      var ops = document.createElement('span');
      ops.className = 'st-ops';
      var pin = document.createElement('span'); pin.textContent = st.pinned ? '↓' : '↑'; pin.title = st.pinned ? '取消置顶' : '置顶';
      var rn = document.createElement('span'); rn.textContent = '✎'; rn.title = '重命名';
      var del = document.createElement('span'); del.textContent = '✕'; del.title = '删除';
      pin.addEventListener('click', function (e) { e.stopPropagation(); toggleStickyPin(st); });
      rn.addEventListener('click', function (e) { e.stopPropagation(); renameSticky(st); });
      del.addEventListener('click', function (e) { e.stopPropagation(); deleteSticky(st); });
      ops.appendChild(pin); ops.appendChild(rn); ops.appendChild(del);
      if (card) {
        var preview = document.createElement('div');
        preview.className = 'st-preview';
        // 卡片里保留原文换行（不再把多行挤成一行），配合 CSS 的 white-space:pre-wrap 按行显示
        preview.textContent = st.locked ? '🔒 已加密，点击解锁查看' : ((st.text || '').trim() || '点击开始记录…');
        var time = document.createElement('div');
        time.className = 'st-time';
        time.textContent = (st.updated || '').replace('T', ' ').substring(5, 16);
        item.appendChild(name); item.appendChild(preview); item.appendChild(time); item.appendChild(ops);
      } else {
        item.appendChild(name); item.appendChild(ops);
      }
      item.addEventListener('click', function () { openSticky(st.id); });
      list.appendChild(item);
    });
  }

  function finishOpenStickyUI(st, html, pwd) {
    closeTodoMode();
    state.currentStickyId = st.id;
    state.rememberedStickyId = st.id;
    state.stickyView = 'edit';
    if (pwd) state.stickyPasswords[st.id] = pwd;
    delete state.stickyLeftAt[st.id];
    setEditorEditable();
    setEditorHtml(html || '');
    $('curDate').textContent = (st.locked ? '🔒 ' : '') + st.name;
    state.dirty = false;
    state.lastUpdated = st.updated || '';
    resetUndoStack(); updateCounts(); setSaveState(st.locked ? '已加密' : '已保存');
    state.savedSig = sigOf(cleanEditorHtml(), editorPlainText(), !!st.locked);
    updateLockBtn();
    renderStickyList(); renderDates();
    if (isNarrow()) { haptic(8); setMobileTab('sticky-edit'); }
  }

  function showLockedSticky(st) {
    closeTodoMode();
    state.currentStickyId = st.id;
    state.rememberedStickyId = st.id;
    state.stickyView = 'edit';
    state.dirty = false;
    setEditorLocked('🔒 便签「' + st.name + '」已单独加密，点击右上角「🔒 解锁」输入密码查看');
    $('curDate').textContent = '🔒 ' + st.name;
    updateCounts();
    renderStickyList(); renderDates();
    if (isNarrow()) { haptic(8); setMobileTab('sticky-edit'); }
  }

  function unlockStickyAndOpen(st) {
    var fromDetail = (state.mtab === 'sticky-edit');
    askPassword('解锁便签「' + st.name + '」', '该便签已单独加密，请输入密码解锁', function (pwd) {
      if (pwd === null) {
        // 手机端从便签列表点开加密便签后直接关闭/取消密码框：留在列表页，不进入便签详情
        if (isNarrow() && !fromDetail) {
          state.stickyView = 'list';
          if (state.rememberedStickyId === st.id && state.currentStickyId !== st.id) state.rememberedStickyId = '';
          renderStickyList();
          return;
        }
        showLockedSticky(st);
        return;
      }
      try {
        var d = decryptItem(pwd, st.cipher || '');
        finishOpenStickyUI(st, d.html, pwd);
      } catch (e) {
        toast('密码错误，请重试');
        unlockStickyAndOpen(st);
      }
    });
  }

  function openSticky(id) {
    var st = null;
    state.stickies.forEach(function (x) { if (x.id === id) st = x; });
    if (!st) return;
    if (state.currentStickyId === id && state.mtab === 'sticky-edit' && !state.appLocked) {
      if (st.locked && !state.stickyPasswords[id]) { /* 保持锁定占位 */ }
      return;
    }
    if (state.dirty) saveNow();
    markCurrentLeft();
    if (st.locked && st.cipher) {
      var cached = state.stickyPasswords[st.id];
      if (cached) {
        var leftAt = state.stickyLeftAt[st.id];
        if (leftAt && Date.now() - leftAt >= autoLockMs()) {
          // 离开超过自动锁定时长：缓存口令作废，需重新输入密码
          delete state.stickyPasswords[st.id]; delete state.stickyLeftAt[st.id]; cached = null;
        } else {
          delete state.stickyLeftAt[st.id]; // 回到该便签，恢复活动状态
        }
      }
      if (cached) {
        try { var d = decryptItem(cached, st.cipher); finishOpenStickyUI(st, d.html, null); return; }
        catch (e) { delete state.stickyPasswords[st.id]; }
      }
      unlockStickyAndOpen(st);
      return;
    }
    finishOpenStickyUI(st, st.html || '', null);
  }

  function newSticky() {
    askPrompt({ title: '新建便签', label: '便签名称：', value: '未命名便签', placeholder: '输入便签名称' }, function (name) {
      if (name === null) return;
      name = (name || '').trim() || '未命名便签';
      var st = {
        id: 'st_' + Date.now() + '_' + Math.random().toString(36).slice(2, 8),
        name: name, html: '', text: '', updated: localIso()
      };
      state.stickies.push(st);
      post('/api/stickies', { stickies: state.stickies, updated: localIso() }).then(function (r) {
        if (r && r.updated) state.lastStickiesUpdated = r.updated;
        openSticky(st.id);
      });
    });
  }

  function renameSticky(st) {
    askPrompt({ title: '重命名便签', label: '便签名称：', value: st.name, placeholder: '输入便签名称' }, function (name) {
      if (name === null) return;
      st.name = (name || '').trim() || st.name;
      st.updated = localIso();
      post('/api/stickies', { stickies: state.stickies, updated: localIso() }).then(function (r) {
        if (r && r.updated) state.lastStickiesUpdated = r.updated;
        renderStickyList();
        if (st.id === state.currentStickyId) $('curDate').textContent = (st.locked ? '🔒 ' : '') + st.name;
      });
    });
  }

  function toggleStickyPin(st) {
    st.pinned = !st.pinned;
    post('/api/stickies', { stickies: state.stickies, updated: localIso() }).then(function (r) {
      if (r && r.updated) state.lastStickiesUpdated = r.updated;
      renderStickyList();
    });
  }

  function deleteSticky(st) {
    confirm('确定删除便签「' + st.name + '」吗？此操作不可撤销。', function () {
      var doDelete = function (pwd) {
        if (!pwd && st.locked && st.cipher) return;
        state.stickies = state.stickies.filter(function (x) { return x.id !== st.id; });
        delete state.stickyPasswords[st.id];
        delete state.stickyLeftAt[st.id];
        var payload = { stickies: state.stickies, updated: localIso() };
        if (pwd) { payload.passwords = {}; payload.passwords[st.id] = pwd; }
        post('/api/stickies', payload).then(function (r) {
          if (r && r.error === 'password_required') { toast('密码错误，删除已取消'); return; }
          if (r && r.updated) state.lastStickiesUpdated = r.updated;
          if (st.id === state.currentStickyId) {
            state.currentStickyId = null;
            if (state.rememberedStickyId === st.id) { state.rememberedStickyId = ''; state.stickyView = 'list'; }
            switchDate(todayStr());
          }
          renderStickyList();
        });
      };
      if (st.locked && st.cipher) {
        askPasswordVerify('删除加密便签「' + st.name + '」', '该便签已单独加密，请输入密码确认删除',
          function (pwd) { decryptItem(pwd, st.cipher); return true; },
          doDelete);
      } else doDelete('');
    });
  }

  // ---------- 待办（与速记、便签分开）：多个待办页面、完成框、已完成为栏、到点提醒 ----------
  function isTodoOpen() { return document.body.classList.contains('todo-open'); }
  function closeTodoMode() { document.body.classList.remove('todo-open'); }
  function todoFind(id) {
    var hit = null;
    state.todos.forEach(function (x) { if (x.id === id) hit = x; });
    return hit;
  }
  function curTodoPage() {
    if (!state.currentTodoId) return null;
    return todoFind(state.currentTodoId);
  }
  function todoFindItem(page, itemId) {
    var hit = null;
    if (page && page.items) page.items.forEach(function (x) { if (x.id === itemId) hit = x; });
    return hit;
  }
  function touchTodoItem(page, it) {
    var now = localIso();
    it.updated = now;
    if (page) page.updated = now;
  }
  function touchTodoPage(page) { if (page) page.updated = localIso(); }

  function parseLocalDateTime(s) {
    var m = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(String(s || ''));
    if (!m) return null;
    return new Date(parseInt(m[1], 10), parseInt(m[2], 10) - 1, parseInt(m[3], 10),
                    parseInt(m[4], 10), parseInt(m[5], 10), 0, 0);
  }
  function remindInputValue(s) {
    var m = /^(\d{4}-\d{2}-\d{2})T(\d{2}:\d{2})/.exec(String(s || ''));
    return m ? (m[1] + 'T' + m[2]) : '';
  }
  function defaultRemindValue() {
    var d = new Date(Date.now() + 3600000);
    d.setSeconds(0, 0);
    d.setMinutes(Math.ceil(d.getMinutes() / 5) * 5);
    function p(n) { return n < 10 ? '0' + n : '' + n; }
    return d.getFullYear() + '-' + p(d.getMonth() + 1) + '-' + p(d.getDate()) + 'T' + p(d.getHours()) + ':' + p(d.getMinutes());
  }
  function fmtRemind(s) {
    var m = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(String(s || ''));
    if (!m) return '';
    var d = new Date(parseInt(m[1], 10), parseInt(m[2], 10) - 1, parseInt(m[3], 10), parseInt(m[4], 10), parseInt(m[5], 10));
    var now = new Date();
    var hm = m[4] + ':' + m[5];
    if (d.getFullYear() === now.getFullYear() && d.getMonth() === now.getMonth() && d.getDate() === now.getDate()) return '今天 ' + hm;
    if (d.getFullYear() === now.getFullYear()) return parseInt(m[2], 10) + '月' + parseInt(m[3], 10) + '日 ' + hm;
    return m[1] + '-' + m[2] + '-' + m[3] + ' ' + hm;
  }

  function loadTodos() {
    return api('/api/todos').then(function (r) {
      state.todos = r.todos || [];
      state.lastTodosUpdated = r.updated || '';
      if (state.currentTodoId && !todoFind(state.currentTodoId)) {
        state.currentTodoId = state.todos.length ? state.todos[0].id : null;
      }
      renderTodoAll();
      checkTodoReminders();
    }).catch(function () { });
  }
  function saveTodos(silent) {
    var payload = { todos: state.todos, updated: localIso() };
    return post('/api/todos', payload).then(function (r) {
      if (r && r.updated && String(r.updated) > String(state.lastTodosUpdated || '')) state.lastTodosUpdated = r.updated;
      if (r && r.error && !silent) toast('待办保存失败');
      return r;
    }).catch(function () { if (!silent) toast('待办保存失败，请稍后重试'); });
  }
  function scheduleTodoSave() {
    clearTimeout(state.todoSaveTimer);
    state.todoSaveTimer = setTimeout(function () {
      state.todoSaveTimer = null;
      saveTodos(true);
    }, 800);
  }
  function flushTodoSave() {
    if (state.todoSaveTimer) {
      clearTimeout(state.todoSaveTimer);
      state.todoSaveTimer = null;
      saveTodos(true);
    }
  }

  function renderTodoAll() {
    renderTodoSidebar();
    renderTodoChips();
    renderTodoPane();
    updateTodoNotifyState();
  }

  function renderTodoSidebar() {
    var list = $('todoList');
    if (!list) return;
    list.innerHTML = '';
    if ($('todoCount')) $('todoCount').textContent = state.todos.length;
    state.todos.forEach(function (page) {
      var item = document.createElement('div');
      var active = page.id === state.currentTodoId && isTodoOpen();
      item.className = 'sticky-item todo-side-item' + (active ? ' active' : '');
      if (active) item.classList.add('active');
      var name = document.createElement('span');
      name.className = 'st-name';
      var left = (page.items || []).filter(function (x) { return !x.done; }).length;
      name.textContent = page.name + (left ? ' · ' + left : '');
      name.title = page.name;
      var ops = document.createElement('span');
      ops.className = 'st-ops';
      var rn = document.createElement('span'); rn.textContent = '✎'; rn.title = '重命名';
      var del = document.createElement('span'); del.textContent = '✕'; del.title = '删除';
      rn.addEventListener('click', function (e) { e.stopPropagation(); renameTodoPage(page); });
      del.addEventListener('click', function (e) { e.stopPropagation(); deleteTodoPage(page); });
      ops.appendChild(rn); ops.appendChild(del);
      item.appendChild(name); item.appendChild(ops);
      item.addEventListener('click', function () { openTodoPage(page.id); });
      list.appendChild(item);
    });
  }

  function renderTodoChips() {
    var chips = $('todoChips');
    if (!chips) return;
    chips.innerHTML = '';
    state.todos.forEach(function (page) {
      var b = document.createElement('button');
      b.type = 'button';
      b.className = 'todo-chip' + (page.id === state.currentTodoId ? ' active' : '');
      b.textContent = page.name;
      b.title = page.name;
      b.addEventListener('click', function () { openTodoPage(page.id); });
      chips.appendChild(b);
    });
    var add = document.createElement('button');
    add.type = 'button';
    add.className = 'todo-chip todo-chip-add';
    add.textContent = '＋ 新建待办';
    add.addEventListener('click', newTodoPage);
    chips.appendChild(add);
  }

  function todoRemindMeta(it) {
    if (!it.remindAt) return { cls: '', text: '⏰ 提醒', title: '点击设置提醒时间' };
    var d = parseLocalDateTime(it.remindAt);
    var label = fmtRemind(it.remindAt) || it.remindAt;
    var title = '提醒时间：' + String(it.remindAt).replace('T', ' ');
    if (it.reminded) return { cls: 'has reminded', text: '🔔 已提醒', title: title + '（已提醒，点击修改）' };
    if (d && d.getTime() <= Date.now()) return { cls: 'past', text: '⏰ 已到点', title: title + '（已到点，点击修改）' };
    return { cls: 'has', text: '⏰ ' + label, title: title + '（点击修改）' };
  }

  function buildTodoItemEl(page, it, done) {
    var row = document.createElement('div');
    row.className = 'todo-item' + (done ? ' done' : '');
    row.setAttribute('data-id', it.id);

    var cb = document.createElement('button');
    cb.type = 'button';
    cb.className = 'todo-check' + (done ? ' checked' : '');
    cb.textContent = '✓';
    cb.title = done ? '取消完成，移回未完成' : '标记完成，移到已完成';
    cb.setAttribute('aria-label', cb.title);
    cb.setAttribute('aria-pressed', done ? 'true' : 'false');
    cb.addEventListener('click', function () { toggleTodoItem(page, it); });
    row.appendChild(cb);

    var main = document.createElement('div');
    main.className = 'todo-main';
    var input = document.createElement('input');
    input.type = 'text';
    input.className = 'todo-text';
    input.value = it.text || '';
    input.placeholder = '待办内容';
    input.setAttribute('aria-label', '待办内容');
    input.addEventListener('input', function () {
      it.text = input.value;
      touchTodoItem(page, it);
      scheduleTodoSave();
    });
    input.addEventListener('keydown', function (e) {
      if (e.key === 'Enter') { e.preventDefault(); input.blur(); }
    });
    input.addEventListener('blur', function () {
      var v = (input.value || '').trim();
      if (!v) {
        input.value = it.text || '';
        if (!(it.text || '').trim()) toast('待办内容不能为空');
        else toast('已保留原内容');
        return;
      }
      if (v !== input.value) input.value = v;
      if (v !== it.text) { it.text = v; touchTodoItem(page, it); }
      flushTodoSave();
    });
    main.appendChild(input);

    row.appendChild(main);

    if (!done) {
      var rm = todoRemindMeta(it);
      var rb = document.createElement('button');
      rb.type = 'button';
      rb.className = 'todo-remind-btn ' + rm.cls;
      rb.textContent = rm.text;
      rb.title = rm.title;
      rb.setAttribute('aria-label', rm.title);
      rb.addEventListener('click', function () { openTodoRemind(page, it); });
      row.appendChild(rb);
    }

    var del = document.createElement('button');
    del.type = 'button';
    del.className = 'todo-del';
    del.textContent = '✕';
    del.title = '删除这条待办';
    del.setAttribute('aria-label', '删除这条待办');
    del.addEventListener('click', function () { deleteTodoItem(page, it); });
    row.appendChild(del);
    return row;
  }

  function renderTodoPane() {
    var page = curTodoPage();
    var nameEl = $('todoCurName');
    var renameBtn = $('todoRenameBtn');
    var delBtn = $('todoDeleteBtn');
    var activeList = $('todoActiveList');
    var doneList = $('todoDoneList');
    if (!activeList || !doneList) return;
    activeList.innerHTML = '';
    doneList.innerHTML = '';
    if (nameEl) nameEl.textContent = page ? page.name : '还没有待办页';
    if (nameEl) nameEl.title = page ? page.name : '';
    if (renameBtn) renameBtn.disabled = !page;
    if (delBtn) delBtn.disabled = !page;
    var items = page ? (page.items || []) : [];
    var active = items.filter(function (x) { return !x.done; });
    var done = items.filter(function (x) { return x.done; });
    if ($('todoActiveCount')) $('todoActiveCount').textContent = active.length;
    if ($('todoDoneCount')) $('todoDoneCount').textContent = done.length;
    active.forEach(function (it) { activeList.appendChild(buildTodoItemEl(page, it, false)); });
    done.forEach(function (it) { doneList.appendChild(buildTodoItemEl(page, it, true)); });
    var empty = $('todoEmpty'), doneEmpty = $('todoDoneEmpty');
    if (empty) {
      empty.style.display = active.length ? 'none' : 'block';
      empty.textContent = page ? '还没有待办，写一条吧' : '还没有待办页面，点击上方「＋ 新建待办」开始';
    }
    if (doneEmpty) doneEmpty.style.display = done.length ? 'none' : 'block';
  }

  function ensureTodoPage(silent) {
    var page = curTodoPage();
    if (page) return page;
    page = {
      id: 'td_' + Date.now() + '_' + Math.random().toString(36).slice(2, 8),
      name: '我的待办', items: [], updated: localIso()
    };
    state.todos.push(page);
    state.currentTodoId = page.id;
    if (!silent) saveTodos();
    return page;
  }

  function openTodoPage(id) {
    var page = todoFind(id);
    if (!page) return;
    if (state.currentTodoId === id && isTodoOpen()) { renderTodoAll(); return; }
    if (state.dirty) saveNow();
    markCurrentLeft();
    flushTodoSave();
    state.currentTodoId = id;
    document.body.classList.add('todo-open');
    renderDates();
    renderStickyList();
    if (isNarrow()) {
      state.mtab = 'todos';
      document.body.setAttribute('data-mtab', 'todos');
      positionNavIndicator('todos');
    }
    renderTodoAll();
  }

  function newTodoPage() {
    askPrompt({ title: '新建待办', label: '待办页名称：', value: '未命名待办', placeholder: '例如：今天要做的事' }, function (name) {
      if (name === null) return;
      name = (name || '').trim() || '未命名待办';
      var page = {
        id: 'td_' + Date.now() + '_' + Math.random().toString(36).slice(2, 8),
        name: name, items: [], updated: localIso()
      };
      state.todos.push(page);
      state.currentTodoId = page.id;
      saveTodos();
      openTodoPage(page.id);
      renderTodoAll();
    });
  }

  function renameTodoPage(page) {
    if (!page) return;
    askPrompt({ title: '重命名待办', label: '待办页名称：', value: page.name, placeholder: '输入待办页名称' }, function (name) {
      if (name === null) return;
      var v = (name || '').trim();
      if (!v) return;
      page.name = v;
      touchTodoPage(page);
      saveTodos();
      renderTodoAll();
    });
  }

  function deleteTodoPage(page) {
    if (!page) return;
    confirm('确定删除待办页「' + page.name + '」吗？其中的待办会一并删除，不可恢复。', function () {
      state.todos = state.todos.filter(function (x) { return x.id !== page.id; });
      if (state.currentTodoId === page.id) {
        state.currentTodoId = state.todos.length ? state.todos[0].id : null;
      }
      saveTodos();
      renderTodoAll();
      toast('已删除待办页');
    });
  }

  function addTodoFromInput() {
    var input = $('todoInput');
    if (!input) return;
    var text = (input.value || '').trim();
    if (!text) { input.focus(); return; }
    var page = ensureTodoPage(true);
    var now = localIso();
    var it = {
      id: 'ti_' + Date.now() + '_' + Math.random().toString(36).slice(2, 8),
      text: text, done: false, doneAt: '', remindAt: '', reminded: false,
      created: now, updated: now
    };
    page.items = page.items || [];
    page.items.push(it);
    touchTodoItem(page, it);
    input.value = '';
    saveTodos();
    renderTodoAll();
    input.focus();
  }

  function toggleTodoItem(page, it) {
    it.done = !it.done;
    it.doneAt = it.done ? localIso() : '';
    touchTodoItem(page, it);
    saveTodos();
    renderTodoAll();
    toast(it.done ? '已完成，移到「已完成」' : '已恢复到「未完成」');
  }

  function deleteTodoItem(page, it) {
    page.items = (page.items || []).filter(function (x) { return x.id !== it.id; });
    touchTodoPage(page);
    saveTodos();
    renderTodoAll();
    toast('已删除待办');
  }

  // ----- 待办提醒弹窗 -----
  function openTodoRemind(page, it) {
    if (!page || !it) return;
    state.todoRemindCtx = { page: page, item: it };
    $('todoRemindText').textContent = '待办：' + ((it.text || '').trim() || '（未填写）');
    $('todoRemindAt').value = remindInputValue(it.remindAt) || defaultRemindValue();
    $('todoRemindClear').style.display = it.remindAt ? '' : 'none';
    $('todoRemindPanel').style.display = 'flex';
    setTimeout(function () { try { $('todoRemindAt').focus(); } catch (e) { } }, 60);
  }
  function closeTodoRemind() {
    state.todoRemindCtx = null;
    $('todoRemindPanel').style.display = 'none';
  }
  function submitTodoRemind() {
    var ctx = state.todoRemindCtx;
    if (!ctx) { closeTodoRemind(); return; }
    var v = ($('todoRemindAt').value || '').slice(0, 16);
    if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(v) || !parseLocalDateTime(v)) {
      toast('请选择有效的提醒时间'); return;
    }
    if (ctx.item.done) { closeTodoRemind(); toast('已完成的待办不需要提醒'); return; }
    ctx.item.remindAt = v;
    ctx.item.reminded = false;
    touchTodoItem(ctx.page, ctx.item);
    closeTodoRemind();
    saveTodos();
    renderTodoAll();
    toast('已设置提醒：' + fmtRemind(v));
    if ('Notification' in window && Notification.permission === 'default') {
      try {
        Notification.requestPermission().then(function () { updateTodoNotifyState(); }).catch(function () { });
      } catch (e) { }
    }
  }
  function clearTodoRemind() {
    var ctx = state.todoRemindCtx;
    if (!ctx) { closeTodoRemind(); return; }
    ctx.item.remindAt = '';
    ctx.item.reminded = false;
    touchTodoItem(ctx.page, ctx.item);
    closeTodoRemind();
    saveTodos();
    renderTodoAll();
    toast('已清除提醒');
  }

  // ----- 到点提醒：系统通知 + 页面内弹层 + 提示音 -----
  function updateTodoNotifyState() {
    var el = $('todoNotifyState'), btn = $('todoNotifyBtn');
    if (!el || !btn) return;
    if (!('Notification' in window)) {
      el.textContent = '🔔 当前环境不支持系统通知：到点会在页面内弹层提醒';
      el.classList.remove('on');
      btn.textContent = '测试提醒';
      return;
    }
    var p = Notification.permission;
    if (p === 'granted') {
      el.textContent = '🔔 系统通知已开启：到点会弹出浏览器通知，并在页面内提醒';
      el.classList.add('on');
      btn.textContent = '发送测试提醒';
    } else if (p === 'denied') {
      el.textContent = '🔔 系统通知被拒绝：仍会在页面内弹层提醒（可在浏览器设置中允许通知）';
      el.classList.remove('on');
      btn.textContent = '测试提醒';
    } else {
      el.textContent = '🔔 系统通知未开启：点击右侧授权（未授权也会页面内提醒）';
      el.classList.remove('on');
      btn.textContent = '开启系统通知';
    }
  }
  function playTodoChime() {
    try {
      var AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return;
      if (!state.todoAudioCtx) state.todoAudioCtx = new AC();
      var ctx = state.todoAudioCtx;
      if (ctx.state === 'suspended') { try { ctx.resume(); } catch (e) { } }
      var t = ctx.currentTime + 0.02;
      [880, 1174.66].forEach(function (freq, i) {
        var o = ctx.createOscillator(), g = ctx.createGain();
        o.type = 'sine'; o.frequency.value = freq;
        g.gain.setValueAtTime(0.0001, t + i * 0.18);
        g.gain.exponentialRampToValueAtTime(0.18, t + i * 0.18 + 0.02);
        g.gain.exponentialRampToValueAtTime(0.0001, t + i * 0.18 + 0.28);
        o.connect(g); g.connect(ctx.destination);
        o.start(t + i * 0.18); o.stop(t + i * 0.18 + 0.32);
      });
    } catch (e) { }
  }
  function showTodoReminder(info) {
    playTodoChime();
    // 1）页面内提醒卡片：即使没有系统通知权限也不会漏掉
    var host = $('todoAlerts');
    if (host) {
      var card = document.createElement('div');
      card.className = 'todo-alert';
      var title = document.createElement('div');
      title.className = 'ta-title';
      title.textContent = '⏰ 待办提醒' + (info.pageName ? ' · ' + info.pageName : '');
      var text = document.createElement('div');
      text.className = 'ta-text';
      text.textContent = info.text || '待办时间到了';
      var foot = document.createElement('div');
      foot.className = 'ta-foot';
      var view = document.createElement('button');
      view.type = 'button'; view.className = 'ta-btn primary'; view.textContent = '查看';
      var ok = document.createElement('button');
      ok.type = 'button'; ok.className = 'ta-btn'; ok.textContent = '知道了';
      var dismiss = function () { if (card.parentNode) card.parentNode.removeChild(card); };
      view.addEventListener('click', function () {
        dismiss();
        if (info.pageId && todoFind(info.pageId)) openTodoPage(info.pageId);
      });
      ok.addEventListener('click', dismiss);
      foot.appendChild(view); foot.appendChild(ok);
      card.appendChild(title); card.appendChild(text); card.appendChild(foot);
      host.appendChild(card);
    }
    // 2）系统通知（已授权时）
    if ('Notification' in window && Notification.permission === 'granted') {
      try {
        var n = new Notification('待办提醒 · ' + (info.pageName || '待办'), {
          body: info.text || '待办时间到了',
          tag: 'dailynote-todo-' + (info.itemId || 'test') + '-' + (info.remindAt || ''),
          icon: 'favicon.png'
        });
        n.onclick = function () {
          try { window.focus(); } catch (e) { }
          if (info.pageId && todoFind(info.pageId)) openTodoPage(info.pageId);
          try { n.close(); } catch (e) { }
        };
      } catch (e) { }
    }
  }
  function checkTodoReminders() {
    var now = Date.now();
    var due = [];
    var changed = false;
    state.todos.forEach(function (page) {
      (page.items || []).forEach(function (it) {
        if (it.done || it.reminded || !it.remindAt) return;
        var d = parseLocalDateTime(it.remindAt);
        if (!d || d.getTime() > now) return;
        var key = page.id + '|' + it.id + '|' + it.remindAt;
        if (state.todoAlerted[key]) {
          // 已经弹过提醒（防止保存失败时每 2 秒重复提醒），补记状态
          it.reminded = true; touchTodoItem(page, it); changed = true; return;
        }
        state.todoAlerted[key] = true;
        it.reminded = true;
        touchTodoItem(page, it);
        changed = true;
        due.push({ pageId: page.id, pageName: page.name, itemId: it.id, text: it.text, remindAt: it.remindAt });
      });
    });
    if (!changed) return;
    saveTodos(true);
    if (isTodoOpen()) renderTodoAll();
    else renderTodoSidebar();
    due.forEach(function (d) { showTodoReminder(d); });
  }
  function onTodoNotifyBtn() {
    function doTest() {
      var page = curTodoPage();
      playTodoChime();
      showTodoReminder({
        pageId: page ? page.id : '',
        pageName: page ? page.name : '待办',
        itemId: 'test',
        text: '这是一条测试提醒，到点就是这样通知你的',
        remindAt: ''
      });
    }
    if (!('Notification' in window)) {
      toast('当前环境不支持系统通知，使用页面内提醒');
      doTest();
      return;
    }
    if (Notification.permission === 'granted') { doTest(); return; }
    if (Notification.permission === 'denied') {
      toast('系统通知已被拒绝，使用页面内提醒');
      doTest();
      return;
    }
    try {
      Notification.requestPermission().then(function (p) {
        updateTodoNotifyState();
        if (p === 'granted') { toast('系统通知已开启'); doTest(); }
        else { toast('未获得通知权限，仍会使用页面内提醒'); doTest(); }
      }).catch(function () { updateTodoNotifyState(); doTest(); });
    } catch (e) { updateTodoNotifyState(); doTest(); }
  }

  // ---------- 日历选择 ----------
  function toggleCalendar() {
    var panel = $('calPanel');
    var open = !panel.classList.contains('open');
    panel.classList.toggle('open', open);
    if (open) {
      var y = $('filterYear').value;
      var m = $('filterMonth').value;
      var anchor = (state.current || todayStr()).split('-');
      state.calMonth = (y !== '0' ? y : anchor[0]) + '-' + (m !== '0' ? String(m).padStart(2, '0') : anchor[1]);
      renderCalendar();
    }
  }

  function renderCalendar() {
    if (!state.calMonth) return;
    var parts = state.calMonth.split('-');
    var y = parseInt(parts[0], 10), m = parseInt(parts[1], 10);
    $('calTitle').textContent = y + '年 ' + m + '月';
    var grid = $('calGrid');
    var html = '';
    ['日', '一', '二', '三', '四', '五', '六'].forEach(function (w) { html += '<div class="wd">' + w + '</div>'; });
    var firstDow = new Date(y, m - 1, 1).getDay();
    var days = new Date(y, m, 0).getDate();
    for (var i = 0; i < firstDow; i++) html += '<div class="cell empty"></div>';
    var recorded = {};
    state.dates.forEach(function (d) { recorded[d] = true; });
    for (var d = 1; d <= days; d++) {
      var ds = y + '-' + String(m).padStart(2, '0') + '-' + String(d).padStart(2, '0');
      html += '<div class="cell' + (recorded[ds] ? ' has' : '') + '" data-date="' + ds + '">' + d + '</div>';
    }
    grid.innerHTML = html;
    Array.prototype.forEach.call(grid.querySelectorAll('.cell.has'), function (el) {
      el.addEventListener('click', function () {
        switchDate(el.getAttribute('data-date'));
        $('calPanel').classList.remove('open');
        if (isNarrow()) setMobileTab('notes');
      });
    });
  }

  function applyNoteContent(date, html, locked, pwd, updated) {
    if (state.current !== date) return;
    setEditorEditable();
    setEditorHtml(html || '');
    state.dirty = false;
    state.lastUpdated = updated || '';
    state.noteLocked = !!locked;
    state.noteUnlocked = !!locked;
    state.notePassword = pwd || null;
    delete state.noteLeftAt[date];
    resetUndoStack();
    updateCounts();
    setSaveState(locked ? '已加密' : '已保存');
    state.savedSig = sigOf(cleanEditorHtml(), editorPlainText(), !!locked);
    updateLockBtn();
  }

  function showLockedNote(date, info) {
    if (state.current !== date) return;
    state.noteLocked = true;
    state.noteUnlocked = false;
    state.notePassword = null;
    state.lastUpdated = info.updated || '';
    state.dirty = false;
    setEditorLocked('🔒 这篇速记已单独加密，点击右上角「🔒 解锁」输入密码查看');
    $('charCount').textContent = '已加密';
    updateLockBtn();
  }

  function unlockNoteLoop(date, info) {
    askPassword('解锁速记 ' + date, '这篇速记已单独加密，请输入密码解锁', function (pwd) {
      if (state.current !== date) return;
      if (pwd === null) { showLockedNote(date, info); return; }
      try {
        var d = decryptItem(pwd, info.cipher || '');
        state.notePasswords[date] = pwd;
        delete state.noteLeftAt[date];
        applyNoteContent(date, d.html, true, pwd, info.updated);
      } catch (e) {
        toast('密码错误，请重试');
        unlockNoteLoop(date, info);
      }
    });
  }

  function switchDate(date) {
    if (state.dirty) saveNow();
    markCurrentLeft();
    closeTodoMode();
    state.currentStickyId = null;   // 切回按日期模式
    state.current = date;
    $('curDate').textContent = date + (date === todayStr() ? '（今天）' : '');
    renderDates();
    updateLockBtn();
    api('/api/note?date=' + encodeURIComponent(date)).then(function (r) {
      if (state.current !== date) return;
      if (r.locked) {
        $('curDate').textContent = '🔒 ' + date + (date === todayStr() ? '（今天）' : '');
        var cached = state.notePasswords[date];
        if (cached) {
          var leftAt = state.noteLeftAt[date];
          if (leftAt && Date.now() - leftAt >= autoLockMs()) {
            delete state.notePasswords[date]; delete state.noteLeftAt[date]; cached = null;
          } else {
            delete state.noteLeftAt[date];
          }
        }
        if (cached) {
          try {
            var d = decryptItem(cached, r.cipher || '');
            applyNoteContent(date, d.html, true, cached, r.updated);
            return;
          } catch (e) { delete state.notePasswords[date]; }
        }
        unlockNoteLoop(date, r);
        return;
      }
      delete state.notePasswords[date];
      delete state.noteLeftAt[date];
      applyNoteContent(date, r.html || '', false, null, r.updated);
    });
  }

  // 新建当天的一篇独立日记：yyyy-MM-dd-N，建好后直接打开
  function newNote() {
    var t = todayStr();
    if (state.dirty) saveNow();
    return api('/api/newnote?date=' + encodeURIComponent(t)).then(function (r) {
      return loadDates().then(function () {
        switchDate(r.key);
        renderDates();
      });
    }).then(function () {
      if (isNarrow()) setMobileTab('notes');
    });
  }

  // ---------- 自动同步：检测共享目录里 .hx 是否被 Windows 端改过 ----------
  function checkRemoteChange() {
    // 到点提醒始终检查：即使正在输入速记/便签，也不能漏掉待办提醒
    checkTodoReminders();
    // 日期列表始终轮询：Windows 新建 yyyy-MM-dd-N 后，飞牛端立即出现
    api('/api/dates').then(function (r) {
      var keys = withTodayKeys(r.keys || []);
      if (keys.join('|') !== (state.keys || []).join('|')) {
        state.keys = keys;
        state.dates = r.dates || [];
        if (state.dates.indexOf(todayStr()) < 0) state.dates.unshift(todayStr());
        state.dates.sort(); state.dates.reverse();
        fillYearFilter();
        renderDates();
      }
    }).catch(function () { });

    // 待办文件始终轮询：Windows 新建/修改/完成待办后立即同步；正在改待办文字时不打断输入
    api('/api/todos').then(function (r) {
      var remote = r.updated || '';
      if (!remote || remote === state.lastTodosUpdated) return;
      var ae = document.activeElement;
      if (ae && ae.classList && ae.classList.contains('todo-text')) return;
      flushTodoSave();
      state.todos = r.todos || [];
      state.lastTodosUpdated = remote;
      if (state.currentTodoId && !todoFind(state.currentTodoId)) {
        state.currentTodoId = state.todos.length ? state.todos[0].id : null;
      }
      renderTodoAll();
      checkTodoReminders();
    }).catch(function () { });

    if (state.dirty || state.composing || state.applyingRemote) return;
    var curStickyId = state.currentStickyId;
    // 便签文件始终轮询：即使当前在日期模式，Windows 新建/修改便签也要立刻显示
    api('/api/stickies').then(function (r) {
      var remote = r.updated || '';
      if (remote && remote !== state.lastStickiesUpdated) {
        state.stickies = r.stickies || [];
        state.lastStickiesUpdated = remote;
        renderStickyList();
        if (state.currentStickyId && !isTodoOpen()) {
          var cur = null;
          state.stickies.forEach(function (x) { if (x.id === state.currentStickyId) cur = x; });
          if (cur) {
            if (cur.updated !== state.lastUpdated && !state.dirty && state.currentStickyId === curStickyId) {
              if (cur.locked) {
                if (!cur.cipher) { return; }
                var pwd = state.stickyPasswords[cur.id];
                if (pwd) {
                  try {
                    var d = decryptItem(pwd, cur.cipher);
                    var caret = getCaretGlobalOffset();
                    state.applyingRemote = true;
                    setEditorEditable();
                    setEditorHtml(d.html || '');
                    $('curDate').textContent = '🔒 ' + cur.name;
                    state.lastUpdated = cur.updated || '';
                    state.dirty = false;
                    resetUndoStack(); updateCounts(); setSaveState('已加密');
                    state.savedSig = sigOf(cleanEditorHtml(), editorPlainText(), true);
                    if (caret >= 0) setCaretGlobalOffset(caret);
                    state.applyingRemote = false;
                  } catch (e) { }
                } else {
                  showLockedSticky(cur);
                }
              } else {
                var caret2 = getCaretGlobalOffset();
                state.applyingRemote = true;
                setEditorEditable();
                setEditorHtml(cur.html || '');
                $('curDate').textContent = cur.name;
                state.lastUpdated = cur.updated || '';
                state.dirty = false;
                resetUndoStack(); updateCounts(); setSaveState('已保存');
                state.savedSig = sigOf(cleanEditorHtml(), editorPlainText(), false);
                if (caret2 >= 0) setCaretGlobalOffset(caret2);
                state.applyingRemote = false;
                updateLockBtn();
              }
            }
          } else {
            state.currentStickyId = null;
            switchDate(todayStr());
            if (isNarrow()) applyMobileTab('notes');
          }
        }
      }
    }).catch(function () { });

    if (state.currentStickyId || !state.current || isTodoOpen()) return;
    var curKey = state.current;
    api('/api/note?date=' + encodeURIComponent(state.current)).then(function (r) {
      if (!state.current || state.current !== curKey || state.dirty || state.composing || state.applyingRemote) return;
      var remote = r.updated || '';
      if (!remote || remote === state.lastUpdated) return;
      if (r.locked) {
        var pwd = state.notePasswords[curKey];
        if (pwd) {
          try {
            var d = decryptItem(pwd, r.cipher || '');
            var caret = getCaretGlobalOffset();
            state.applyingRemote = true;
            setEditorEditable();
            setEditorHtml(d.html || '');
            state.lastUpdated = remote;
            state.noteLocked = true; state.noteUnlocked = true; state.notePassword = pwd;
            state.dirty = false;
            resetUndoStack(); updateCounts(); setSaveState('已加密'); updateLockBtn();
            state.savedSig = sigOf(cleanEditorHtml(), editorPlainText(), true);
            if (caret >= 0) setCaretGlobalOffset(caret);
            state.applyingRemote = false;
          } catch (e) { }
        } else {
          showLockedNote(curKey, r);
        }
        return;
      }
      // 对端把这篇改成了未加密内容
      var wasLocked = state.noteLocked;
      state.noteLocked = false; state.noteUnlocked = false; state.notePassword = null;
      delete state.notePasswords[curKey];
      var caret2 = getCaretGlobalOffset();
      state.applyingRemote = true;
      setEditorEditable();
      setEditorHtml(r.html || '');
      state.lastUpdated = remote;
      state.dirty = false;
      resetUndoStack();
      updateCounts();
      setSaveState('已保存'); updateLockBtn();
      state.savedSig = sigOf(cleanEditorHtml(), editorPlainText(), false);
      if (caret2 >= 0) setCaretGlobalOffset(caret2);
      state.applyingRemote = false;
      toast(wasLocked ? '已同步对端的修改' : '已同步 Windows 端的修改');
    }).catch(function () { });
  }

  // ---------- 格式工具栏 ----------
  // 工具栏控件点击会让 editor 失焦从而丢失选区：在 mousedown 阶段阻止默认行为保住选区，
  // 命令执行时选区仍在，格式才作用到正确位置。
  function preserveSelectionOnMouseDown(id) {
    var el = $(id);
    if (!el) return;
    el.addEventListener('mousedown', function (e) { e.preventDefault(); });
  }
  function execFormat(cmd, value) {
    var editor = $('editor');
    editor.focus();
    // 加粗/下划线用传统标签（<b>/<u>），Windows 端 FromHtml 原生识别；
    // 字体/字号/颜色用 CSS span，便于两端统一解析。
    var useCss = (cmd === 'bold' || cmd === 'underline') ? false : true;
    try {
      document.execCommand('styleWithCSS', false, useCss);
      document.execCommand(cmd, false, value);
    } catch (e) { }
    scheduleUndoCommit(); scheduleSave(); updateCounts();
    syncFormatButtons();
  }
  // 把 rgb(r,g,b) / rgba(...) 转成 #rrggbb，供 <input type=color> 使用
  function cssColorToHex(str) {
    if (!str) return null;
    var m = String(str).match(/rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/i);
    if (!m) return null;
    function h(n) { var v = parseInt(n, 10).toString(16); return v.length < 2 ? '0' + v : v; }
    return '#' + h(m[1]) + h(m[2]) + h(m[3]);
  }
  // 取选区起点所在的元素（优先 range 的 startContainer，回退 anchorNode）
  function selectionElement() {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return null;
    var n = null;
    try { n = sel.getRangeAt(0).startContainer; } catch (e) { }
    if (!n) n = sel.anchorNode;
    var el = n && n.nodeType === 3 ? n.parentElement : n;
    return el;
  }
  // 像 Word 一样：读取当前选区（或光标处）的实际样式，同步整条工具栏
  function syncFormatButtons() {
    var b = $('boldBtn'), u = $('underlineBtn');
    try {
      if (b) b.classList.toggle('active', document.queryCommandState('bold'));
      if (u) u.classList.toggle('active', document.queryCommandState('underline'));
    } catch (e) { }

    var editor = $('editor');
    var el = selectionElement();
    if (!el || !editor.contains(el)) return;
    // 光标就落在 editor 根上时，用编辑器的计算样式兜底（不再直接 return）
    var cs;
    try { cs = window.getComputedStyle(el === editor ? editor : el); } catch (e) { return; }
    if (!cs) return;

    // 字号：映射到下拉里最接近的一项
    var fs = parseFloat(cs.fontSize);
    if (fs && $('fontSize')) {
      var sel2 = $('fontSize'), best = null, bestD = 1e9;
      Array.prototype.forEach.call(sel2.options, function (o) {
        var v = parseInt(o.value, 10), d = Math.abs(v - fs);
        if (d < bestD) { bestD = d; best = o.value; }
      });
      if (best != null) sel2.value = best;
    }
    // 字体：按首个字体名匹配下拉项
    var fam = cs.fontFamily || '';
    var firstFont = fam.split(',')[0].replace(/^["']|["']$/g, '').trim().toLowerCase();
    if (firstFont && $('fontFamily')) {
      var ff = $('fontFamily'), matchVal = null;
      Array.prototype.forEach.call(ff.options, function (o) {
        var oFirst = o.value.split(',')[0].replace(/^["']|["']$/g, '').trim().toLowerCase();
        if (oFirst === firstFont) matchVal = o.value;
      });
      if (matchVal != null) ff.value = matchVal;
    }
    // 字体颜色 / 背景色
    var fg = cssColorToHex(cs.color);
    if (fg && $('foreColor')) $('foreColor').value = fg;
    var bg = cssColorToHex(cs.backgroundColor);
    if (bg && $('backColor') && bg !== '#000000') $('backColor').value = bg;
  }
  // 精确设置选区字号：execCommand('fontSize') 只接受 1~7（渲染尺寸与 px 不符），
  // 直接用 Range 把选区内容包进 style="font-size:Npx" 的 span；飞牛与 Windows 两端
  // 均以 font-size:XXpx 解析，保证字号准确、双端一致，且连续点击 A-/A+ 都能生效。
  function applyFontSizePx(px) {
    var editor = $('editor');
    restoreSelection(state.ctxRange);
    editor.focus();
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return;
    var range = sel.getRangeAt(0);
    try {
      if (range.collapsed) {
        // 无选区：插入带字号的零宽占位并把光标放其后，影响后续输入
        var sp = document.createElement('span');
        sp.style.fontSize = px + 'px';
        sp.appendChild(document.createTextNode('\u200b'));
        range.insertNode(sp);
        var r = document.createRange();
        r.setStart(sp.firstChild, 1); r.collapse(true);
        sel.removeAllRanges(); sel.addRange(r);
      } else {
        // 先清掉选区内已有的 font-size / font[size]，避免内层覆盖外层新字号
        var tmp = document.createElement('div');
        tmp.appendChild(range.cloneContents());
        Array.prototype.forEach.call(tmp.querySelectorAll('[style*="font-size"]'), function (s) {
          s.style.removeProperty('font-size');
        });
        Array.prototype.forEach.call(tmp.querySelectorAll('font[size]'), function (f) {
          f.removeAttribute('size');
        });
        var span = document.createElement('span');
        span.style.fontSize = px + 'px';
        while (tmp.firstChild) span.appendChild(tmp.firstChild);
        range.deleteContents();
        range.insertNode(span);
        // 重新选中新 span 的内容，保证下一次 A-/A+ 继续作用于同一段
        var r2 = document.createRange();
        r2.selectNodeContents(span);
        sel.removeAllRanges(); sel.addRange(r2);
      }
    } catch (e) { }
    state.ctxRange = captureSelection();
    scheduleUndoCommit(); scheduleSave(); updateCounts();
    syncFormatButtons();
  }
  function stepFontSize(delta) {
    var list = Array.prototype.map.call($('fontSize').options, function (o) { return parseInt(o.value, 10); });
    // 以选区"实际字号"为基准找最接近档位，避免下拉被同步后取到旧值导致 A-/A+ 失效
    var el = selectionElement();
    var cur = 16;
    if (el && $('editor').contains(el)) {
      try { cur = parseFloat(window.getComputedStyle(el).fontSize) || 16; } catch (e) { }
    } else {
      cur = parseInt($('fontSize').value, 10) || 16;
    }
    var bestIdx = 0, bestD = 1e9;
    for (var i = 0; i < list.length; i++) {
      var d = Math.abs(list[i] - cur);
      if (d < bestD) { bestD = d; bestIdx = i; }
    }
    var nextIdx = Math.max(0, Math.min(list.length - 1, bestIdx + delta));
    var nextPx = list[nextIdx];
    state.ctxRange = captureSelection();
    $('fontSize').value = String(nextPx);
    applyFontSizePx(nextPx);
  }
  function initFormatBar() {
    preserveSelectionOnMouseDown('fontSizeDown');
    preserveSelectionOnMouseDown('fontSizeUp');
    preserveSelectionOnMouseDown('boldBtn');
    preserveSelectionOnMouseDown('underlineBtn');
    ['foreColor', 'backColor'].forEach(function (id) {
      var el = $(id);
      if (!el) return;
      // color 控件点击会打开系统取色器，选区会丢：mousedown 时抓一次快照
      el.addEventListener('mousedown', function () { state.ctxRange = captureSelection(); });
    });

    $('fontFamily').addEventListener('change', function () {
      restoreSelection(state.ctxRange);
      var v = this.value;
      execFormat('fontName', v || 'inherit');
    });
    $('fontSize').addEventListener('mousedown', function (e) { state.ctxRange = captureSelection(); });
    $('fontSize').addEventListener('change', function () {
      state.ctxRange = state.ctxRange || captureSelection();
      applyFontSizePx(parseInt(this.value, 10) || 16);
    });
    $('fontSizeDown').addEventListener('click', function () { stepFontSize(-1); });
    $('fontSizeUp').addEventListener('click', function () { stepFontSize(1); });
    $('boldBtn').addEventListener('click', function () { execFormat('bold'); });
    $('underlineBtn').addEventListener('click', function () { execFormat('underline'); });
    $('undoBtn').addEventListener('click', function () { doUndo(); });
    $('redoBtn').addEventListener('click', function () { doRedo(); });
    $('foreColor').addEventListener('input', function () { restoreSelection(state.ctxRange); execFormat('foreColor', this.value); });
    $('backColor').addEventListener('input', function () { restoreSelection(state.ctxRange); execFormat('hiliteColor', this.value); });

    // 选区变化时同步按钮高亮
    document.addEventListener('selectionchange', function () {
      var sel = window.getSelection();
      if (sel && sel.rangeCount && $('editor').contains(sel.anchorNode)) {
        state.ctxRange = captureSelection();
        syncFormatButtons();
      }
    });
  }
  function captureSelection() {
    var sel = window.getSelection();
    return sel && sel.rangeCount ? sel.getRangeAt(0).cloneRange() : null;
  }
  function restoreSelection(range) {
    if (!range) return;
    try {
      var sel = window.getSelection();
      sel.removeAllRanges(); sel.addRange(range);
    } catch (e) { }
  }

  // ---------- 自定义撤销 / 重做 ----------
  // contenteditable 原生 undo 会被本程序的重排/自动链接 DOM 改写破坏，
  // 故用 innerHTML 快照自建撤销栈（与 Windows 端 XamlPackage 快照思路一致）。
  function updateUndoButtons() {
    var u = $('undoBtn'), r = $('redoBtn');
    if (u) u.disabled = !(state.undoPos > 0);
    if (r) r.disabled = !(state.undoPos >= 0 && state.undoPos < state.undoStack.length - 1);
  }
  function resetUndoStack() {
    state.undoStack = [cleanEditorHtml()];
    state.undoPos = 0;
    clearTimeout(state.undoTimer);
    updateUndoButtons();
  }
  function commitUndoSnapshot() {
    if (state.applyingUndo || state.applyingRemote) return;
    var html = cleanEditorHtml();
    if (state.undoPos >= 0 && state.undoPos < state.undoStack.length &&
        state.undoStack[state.undoPos] === html) return;
    if (state.undoPos < state.undoStack.length - 1)
      state.undoStack.length = state.undoPos + 1; // 丢弃 redo 分支
    state.undoStack.push(html);
    state.undoPos = state.undoStack.length - 1;
    if (state.undoStack.length > 120) { state.undoStack.shift(); state.undoPos--; }
    updateUndoButtons();
  }
  function scheduleUndoCommit() {
    clearTimeout(state.undoTimer);
    state.undoTimer = setTimeout(commitUndoSnapshot, 350);
  }
  function doUndo() {
    clearTimeout(state.undoTimer);
    commitUndoSnapshot();
    if (state.undoPos <= 0) { toast('没有可撤销的操作'); return; }
    state.undoPos--;
    restoreUndoSnapshot(state.undoStack[state.undoPos]);
  }
  function doRedo() {
    clearTimeout(state.undoTimer);
    if (state.undoPos >= state.undoStack.length - 1) { toast('没有可重做的操作'); return; }
    state.undoPos++;
    restoreUndoSnapshot(state.undoStack[state.undoPos]);
  }
  function restoreUndoSnapshot(html) {
    if (typeof html !== 'string') return;
    var caret = getCaretGlobalOffset();
    state.applyingUndo = true;
    $('editor').innerHTML = html;
    renderAllAudioBars();
    state.dirty = false;
    state.applyingUndo = false;
    if (caret >= 0) setCaretGlobalOffset(caret);
    updateCounts();
    setSaveState('已保存');
    // 撤销后的内容要落盘，否则下次打开又变回去
    state.dirty = true;
    scheduleSave();
    updateUndoButtons();
  }

  // ---------- 保存 ----------
  function setSaveState(text) { $('saveState').textContent = text; }
  function tablePlainText(table) {
    if (!table) return '';
    var rows = [];
    Array.prototype.forEach.call(table.rows || table.querySelectorAll('tr'), function (tr) {
      var cells = [];
      Array.prototype.forEach.call(tr.children, function (td) {
        if (!td || !/^(TD|TH)$/i.test(td.tagName)) return;
        cells.push(blockText(td));
      });
      rows.push(cells.join('\t'));
    });
    return rows.join('\n');
  }
  function isTextBlock(node) {
    return node.nodeType === 1 && /^(P|DIV|H[1-4])$/i.test(node.tagName);
  }
  function getLines() {
    // 编辑器内的每个文本块（p/div/h1-h4）视为一行，img 用占位符表示
    var lines = [];
    var editor = $('editor');
    Array.prototype.forEach.call(editor.childNodes, function (node) {
      if (isTextBlock(node)) {
        lines.push((node.innerText || '').replace(/\n/g, ' '));
      } else if (node.nodeType === 3 && node.nodeValue) {
        lines.push(node.nodeValue);
      } else if (node.nodeType === 1 && node.tagName === 'TABLE') {
        lines.push(tablePlainText(node).replace(/\n/g, ' '));
      } else if (node.nodeType === 1 && node.tagName === 'HR') {
        lines.push('———');
      }
    });
    if (lines.length === 0) lines.push(editor.innerText || '');
    return lines;
  }
  // 纯文本镜像：按块级元素逐行拼接，每行之间只放一个 \n。
  // 不能用 editor.innerText —— 浏览器会在每个 <p> 之间插入两个 \n，
  // Windows 端读到后每个空行都会显示成一个多余空段落。
  // 表格按「单元格 \t、行 \n」展开，与 Windows 端保持同一协商文本。
  function editorPlainText() {
    var editor = $('editor');
    var lines = [];
    Array.prototype.forEach.call(editor.childNodes, function (node) {
      if (isTextBlock(node)) {
        lines.push(blockText(node));
      } else if (node.nodeType === 3 && node.nodeValue) {
        lines.push(node.nodeValue.replace(/\s+$/, ''));
      } else if (node.nodeType === 1 && node.tagName === 'TABLE') {
        lines.push(tablePlainText(node));
      } else if (node.nodeType === 1 && node.tagName === 'HR') {
        lines.push('———');
      }
    });
    if (lines.length === 0) return '';
    return lines.join('\n');
  }
  // 块内纯文本：图片用 \uFFFC 占位（与 WPF 图片段落一致），其余按可见文本拼接。
  // 全文件只保留这一处定义 —— 旧版另有一处同名函数（仅取 innerText、丢图片占位符）
  // 因函数声明提升覆盖了本实现，导致图片行被当成「无内容的空编号行」，回车重建成纯文本时整行图片被删。
  function blockText(block) {
    if (!block) return '';
    if (block.nodeType === 3) return (block.nodeValue || '').replace(/\s+$/, '');
    var out = '';
    Array.prototype.forEach.call(block.childNodes, function (n) {
      if (n.nodeType === 3) out += n.nodeValue;
      else if (n.nodeType === 1 && n.classList && n.classList.contains('dn-audio')) out += '\uFFFC';
      else if (n.nodeType === 1 && n.tagName === 'IMG') out += '\uFFFC';
      else if (n.nodeType === 1 && n.tagName === 'BR') out += '\n';
      else if (n.nodeType === 1) out += (n.innerText || n.textContent || '');
    });
    return out.replace(/\n/g, ' ').replace(/\s+$/, '');
  }
  function updateCounts() {
    var text = editorPlainText();
    $('charCount').textContent = text.length + ' 字';
  }
  function sigOf(html, text, locked) {
    return (locked ? 'L:' : 'P:') + (html || '') + '\u0001' + (text || '');
  }
  function scheduleSave() {
    state.dirty = true;
    setSaveState('保存中…');
    clearTimeout(state.saveTimer);
    // 编辑停止 2 秒后再自动保存（延长防抖时间，减少频繁写盘与跨端同步）
    state.saveTimer = setTimeout(saveNow, 2000);
  }
  function saveNow() {
    if (!state.dirty) return;
    clearTimeout(state.saveTimer);
    var editor = $('editor');
    // 只读取当前 DOM 保存，绝不重写 innerHTML —— 重写会重置光标，
    // 导致「输入 1. 变成 .1」和「回车后光标往上蹦」。编号在回车/删除时已排好。
    var html = cleanEditorHtml();
    var text = editorPlainText();

    // 便签模式：把编辑区内容写回对应便签
    if (state.currentStickyId) {
      var st = null;
      state.stickies.forEach(function (x) { if (x.id === state.currentStickyId) st = x; });
      if (!st) { state.dirty = false; return; }
      var stLocked = !!st.locked;
      var stSig = sigOf(html, text, stLocked);
      // 内容与上次加载/保存完全一致：不自动保存（不刷新 updated，避免触发另一端重载）
      if (stSig === state.savedSig) { state.dirty = false; setSaveState(stLocked ? '已加密' : '已保存'); return; }
      var stPwd = state.stickyPasswords[st.id];
      if (stLocked) {
        if (!stPwd) { state.dirty = false; return; }
        st.cipher = encryptItem(stPwd, html, text);
        st.html = ''; st.text = '';
      } else {
        st.html = html; st.text = text;
      }
      st.updated = localIso();
      state.dirty = false;
      var prevStSig = state.savedSig;
      state.savedSig = stSig;
      post('/api/stickies', { stickies: state.stickies, updated: localIso() }).then(function (r) {
        setSaveState(stLocked ? '已加密' : '已保存');
        if (r && r.updated) state.lastStickiesUpdated = r.updated;
        renderStickyList();
      }).catch(function () { state.savedSig = prevStSig; state.dirty = true; setSaveState('保存失败'); toast('保存失败，请稍后重试'); });
      return;
    }

    if (!state.current) return;
    var noteLocked = !!state.noteLocked;
    var noteSig = sigOf(html, text, noteLocked);
    if (noteSig === state.savedSig) { state.dirty = false; setSaveState(noteLocked ? '已加密' : '已保存'); return; }
    if (noteLocked) {
      if (!state.noteUnlocked || !state.notePassword) return;
      var cipher = encryptItem(state.notePassword, html, text);
      state.dirty = false;
      var prevLockSig = state.savedSig;
      state.savedSig = noteSig;
      post('/api/note', { date: state.current, locked: true, cipher: cipher }).then(function (r) {
        setSaveState('已加密');
        if (r && r.updated) state.lastUpdated = r.updated;
      }).catch(function () {
        state.savedSig = prevLockSig;
        state.dirty = true;
        setSaveState('保存失败');
        toast('保存失败，请稍后重试');
      });
      return;
    }
    state.dirty = false;
    var prevNoteSig = state.savedSig;
    state.savedSig = noteSig;
    post('/api/note', { date: state.current, html: html, text: text }).then(function (r) {
      setSaveState('已保存');
      // 服务端回传刚写入的 updated，避免轮询把"自己的保存"当成对端改动。
      if (r && r.updated) state.lastUpdated = r.updated;
      loadDates().then(renderDates);
    }).catch(function () {
      state.savedSig = prevNoteSig;
      state.dirty = true;
      setSaveState('保存失败');
      toast('保存失败，请稍后重试');
    });
  }

  // ---------- 编辑器：回车编号 ----------
  // 从 range 找到光标所在的「行」：既可能是 <p>/<div>，也可能是尚未被浏览器
  // 包成块的裸文本节点。右键菜单点击后当前 selection 可能变化，所以调用方
  // 应优先传 showContextMenu 保存下来的 state.ctxRange。
  function blockFromRange(range) {
    var editor = $('editor');
    if (!range || !editor.contains(range.startContainer)) return null;
    var node = range.startContainer;
    if (node.nodeType === 3 && node.parentNode === editor) return node; // 裸文本行
    if (node.nodeType === 3) node = node.parentNode;
    while (node && node.parentNode !== editor) node = node.parentNode;
    return (node && node.parentNode === editor) ? node : null;
  }
  function getCaretBlock() {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return null;
    return blockFromRange(sel.getRangeAt(0));
  }
  function caretOffsetIn(block) {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return 0;
    return caretOffsetInRange(block, sel.getRangeAt(0));
  }
  function caretOffsetInRange(block, range) {
    if (!block || !range) return 0;
    if (block.nodeType === 3) return Math.min(range.startOffset, (block.nodeValue || '').length);
    var r = range.cloneRange();
    r.selectNodeContents(block);
    r.setEnd(range.startContainer, range.startOffset);
    return r.toString().length;
  }
  function setCaret(el, offset) {
    var sel = window.getSelection();
    var range = document.createRange();
    if (el.nodeType === 3) {
      range.setStart(el, Math.max(0, Math.min(offset, (el.nodeValue || '').length)));
      range.collapse(true);
    }
    else if (el.childNodes.length === 0) { range.selectNodeContents(el); range.collapse(true); }
    else {
      // 在所有文本节点中按 offset 定位（兼容行内有富内容的情况）
      var walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT, null, false);
      var node, remaining = offset, placed = false;
      while ((node = walker.nextNode())) {
        var len = node.nodeValue.length;
        if (remaining <= len) {
          range.setStart(node, remaining); range.collapse(true); placed = true; break;
        }
        remaining -= len;
      }
      if (!placed) { range.selectNodeContents(el); range.collapse(false); }
    }
    sel.removeAllRanges(); sel.addRange(range);
  }

  // 光标在编辑器内的全局文本偏移（用于重排后精确恢复，避免光标乱跳）
  function getCaretGlobalOffset() {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return -1;
    var r = sel.getRangeAt(0).cloneRange();
    var editor = $('editor');
    if (!editor.contains(r.startContainer)) return -1;
    var pre = r.cloneRange();
    pre.selectNodeContents(editor);
    pre.setEnd(r.startContainer, r.startOffset);
    return pre.toString().length;
  }
  function setCaretGlobalOffset(offset) {
    if (offset < 0) return;
    var editor = $('editor');
    var walker = document.createTreeWalker(editor, NodeFilter.SHOW_TEXT, null, false);
    var node, remaining = offset;
    while ((node = walker.nextNode())) {
      var len = node.nodeValue.length;
      if (remaining <= len) {
        var r = document.createRange();
        r.setStart(node, remaining); r.collapse(true);
        var sel = window.getSelection(); sel.removeAllRanges(); sel.addRange(r);
        return;
      }
      remaining -= len;
    }
    var r2 = document.createRange();
    r2.selectNodeContents(editor); r2.collapse(false);
    var sel2 = window.getSelection(); sel2.removeAllRanges(); sel2.addRange(r2);
  }

  // 生成一个行块（纯文本用 textContent，空行用 <br>，保证是块级元素）
  function makeLine(text) {
    var p = document.createElement('p');
    if (text) p.textContent = text;
    else p.innerHTML = '<br>';
    return p;
  }

  // 行块的纯文本：使用 textContent 保留行尾空格（innerText 会吞掉「2. 」的空格，导致编号与光标错乱）
  function blockPlainText(block) {
    if (!block) return '';
    if (block.nodeType === 3) return block.nodeValue || '';
    return (block.textContent || '').replace(/\u00a0/g, ' ');
  }

  // 删除块开头 count 个纯文本字符（跨文本节点），保留图片/链接等富内容。
  // 用于"退出编号"：只去掉编号前缀，后面的图片原样不动。
  function removeLeadingChars(block, count) {
    if (!block || count <= 0) return;
    var walker = document.createTreeWalker(block, NodeFilter.SHOW_TEXT, null, false);
    var node, remaining = count;
    while (remaining > 0 && (node = walker.nextNode())) {
      var v = node.nodeValue || '';
      if (v.length <= remaining) { node.nodeValue = ''; remaining -= v.length; }
      else { node.nodeValue = v.substring(remaining); remaining = 0; }
    }
  }
  // 只替换行首编号，保留行内样式 / 链接 / 图片等富内容（Windows 端生成的 HTML 常带 span）。
  function replaceBlockNumberPrefix(block, oldLen, newPrefix) {
    if (!block || block.nodeType !== 1 || oldLen <= 0) return;
    var walker = document.createTreeWalker(block, NodeFilter.SHOW_TEXT, null, false);
    var node, remaining = oldLen, empties = [];
    while (remaining > 0 && (node = walker.nextNode())) {
      var v = node.nodeValue || '';
      if (v.length <= remaining) {
        empties.push(node);
        remaining -= v.length;
      } else {
        node.nodeValue = v.substring(remaining);
        remaining = 0;
      }
    }
    if (remaining > 0) return; // 文本不足，放弃改动，避免破坏内容
    empties.forEach(function (n) {
      if (!n.nodeValue && n.parentNode) n.parentNode.removeChild(n);
    });
    if (newPrefix) block.insertBefore(document.createTextNode(newPrefix), block.firstChild);
  }

  function getEditorTextLength() { return editorPlainText().length; }

  // 指定块内按纯文本偏移设置光标（空块也能正确定位到该行，不会落到上一行末尾）
  function setCaretInBlock(block, offset) {
    if (!block) return;
    offset = Math.max(0, offset || 0);
    var sel = window.getSelection();
    var range = document.createRange();
    if (block.nodeType === 3) {
      range.setStart(block, Math.min(offset, (block.nodeValue || '').length));
      range.collapse(true);
    } else {
      var walker = document.createTreeWalker(block, NodeFilter.SHOW_TEXT, null, false);
      var node, remaining = offset, placed = false;
      while ((node = walker.nextNode())) {
        var len = node.nodeValue.length;
        if (remaining <= len) { range.setStart(node, remaining); range.collapse(true); placed = true; break; }
        remaining -= len;
      }
      if (!placed) {
        try { range.setStart(block, 0); } catch (e) { range.selectNodeContents(block); }
        range.collapse(true);
      }
    }
    sel.removeAllRanges(); sel.addRange(range);
  }

  // 捕获 / 恢复光标：以「所在块 + 块内偏移」定位，比全局文本偏移可靠（空块、行尾空格都不会错位）
  function captureCaretPos() {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return null;
    var range = sel.getRangeAt(0);
    if (!range.collapsed) return null;
    var editor = $('editor');
    if (!editor.contains(range.startContainer)) return null;
    var block = blockFromRange(range);
    if (!block) return null;
    return { block: block, offset: caretOffsetInRange(block, range) };
  }
  function restoreCaretPos(pos) {
    if (!pos || !pos.block || !$('editor').contains(pos.block)) return;
    setCaretInBlock(pos.block, pos.offset);
  }

  function isPlainBlock(block) {
    if (!block) return false;
    if (block.nodeType === 3) return true;
    return !block.querySelector('a, img, b, strong, i, em, u, span, font, .dn-audio');
  }

  // 重排编号但保持光标）：按「所在行 + 行内偏移」恢复，绝不用全局字符偏移。
  // 全局偏移不区分段落之间的换行，删空新编号行后会把光标错误地放到上一行结尾。
  function renumberKeepingCaret() {
    var pos = captureCaretPos();
    // 表格 / 标题 / 分割线不参与自动编号；跳过重排避免按全局字符偏移恢复光标时跳到别的格
    if (pos && pos.block && pos.block.nodeType === 1 &&
        (pos.block.tagName === 'TABLE' || pos.block.tagName === 'HR' || /^H[1-4]$/i.test(pos.block.tagName))) return;
    var oldPrefix = (pos && pos.block) ? AN.leadingNumberLength(blockPlainText(pos.block), rules()) : 0;
    renumberEditor();
    if (pos && pos.block && $('editor').contains(pos.block)) {
      var newPrefix = AN.leadingNumberLength(blockPlainText(pos.block), rules());
      var off = pos.offset;
      if (oldPrefix > 0 && newPrefix > 0 && off >= oldPrefix) off = newPrefix + (off - oldPrefix);
      restoreCaretPos({ block: pos.block, offset: off });
    }
  }

  function handleEnter(e, force) {
    if (e.ctrlKey || e.shiftKey || e.altKey) return;
    // 输入法合成期间不处理（e.isComposing 是标准标志）。
    // 注意：Android / iOS 软键盘的回车常带 keyCode 229，但此时并未在合成中；
    // 之前无条件拦掉 229 会导致真机按回车永远走不到无序/有序列表续行逻辑（编号、圆点都不续）。
    // 这里只拦「229 且 key 不是 Enter」的按键，仍避开输入法合成确认键。
    // force=true 用于 beforeinput(insertParagraph/insertLineBreak)：事件本身已确认是真正换行，
    // 即使 WebView 把 isComposing/keyCode 标成合成状态也必须处理。
    if (!force) {
      if (e.isComposing) return;
      if (e.keyCode === 229 && e.key !== 'Enter') return;
    }
    state.composing = false;
    enterPendingTs = 0;
    enterPrevBlock = null;

    var editor = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return;
    var range = sel.getRangeAt(0);
    if (!editor.contains(range.startContainer)) return;
    if (!range.collapsed) return; // 有选区时交给浏览器默认行为

    var block = range.startContainer;
    while (block && block.parentNode !== editor) block = block.parentNode;
    if (!block) return;

    // 光标在表格内部：换行交给浏览器在单元格内创建段落，不参与自动编号
    if (block.nodeType === 1 && block.tagName === 'TABLE') return;

    // 标题 / 分割线：回车在其后创建一个普通段落，光标落到新段
    if (block.nodeType === 1 && (/^H[1-4]$/i.test(block.tagName) || block.tagName === 'HR')) {
      e.preventDefault();
      var newP = makeLine('');
      if (block.tagName !== 'HR') {
        var hSuffix = document.createRange();
        hSuffix.setStart(range.startContainer, range.startOffset);
        hSuffix.setEnd(block, block.childNodes.length);
        var hFrag = hSuffix.extractContents();
        if ((hFrag.textContent || '').length || (hFrag.querySelector && hFrag.querySelector('img, .dn-audio, a, b, strong, span'))) {
          newP.innerHTML = '';
          newP.appendChild(hFrag);
        }
      }
      editor.insertBefore(newP, block.nextSibling);
      setCaretInBlock(newP, blockPlainText(newP).length);
      scheduleUndoCommit(); scheduleSave(); updateCounts();
      updateTableBar();
      return;
    }

    // 含图片/音频的行：用户约定「编号后带图片再回车 = 退出编号，不生成新行」（两端一致）。
    var hasMedia = (block.nodeType === 1 && block.querySelector('img, .dn-audio'));
    if (hasMedia) {
      var rtext = blockText(block);
      var rlen = AN.leadingNumberLength(rtext, rules());
      if (rlen > 0) {
        removeLeadingChars(block, rlen);
        renumberKeepingCaret();
      }
      scheduleUndoCommit();
      scheduleSave(); updateCounts();
      e.preventDefault();
      return;
    }

    var bare = block.nodeType === 3;
    var text = blockPlainText(block);
    var off = bare ? Math.min(range.startOffset, text.length) : caretOffsetInRange(block, range);

    // 无序列表（· ）：换行自动续圆点；空圆点行再回车退出列表
    // 注意：Chrome 在「· 」后继续输入时会吞掉尾随普通空格（变成「·测试」），
    // 所以用 bulletPrefixLen 兼容「· 」「·\u00a0」「·」三种开头，不能写死 indexOf('· ')===0。
    var bpLen = bulletPrefixLen(text);
    if (bpLen > 0) {
      e.preventDefault();
      off = Math.max(off, bpLen);
      var bulletRest = text.substring(bpLen);
      if (!bulletRest.trim()) {
        var blankBullet = makeLine('');
        editor.replaceChild(blankBullet, block);
        setCaretInBlock(blankBullet, 0);
      } else if (bare) {
        var bl1 = makeLine(text.substring(0, off));
        var bl2 = makeLine(BULLET_PREFIX + text.substring(off));
        editor.replaceChild(bl1, block);
        editor.insertBefore(bl2, bl1.nextSibling);
        setCaretInBlock(bl2, 2);
      } else {
        var bSuffix = document.createRange();
        bSuffix.setStart(range.startContainer, range.startOffset);
        bSuffix.setEnd(block, block.childNodes.length);
        var bFrag = bSuffix.extractContents();
        var bNext = document.createElement('p');
        // 先保留「· 」前缀再拼接光标后的内容：之前写成 textContent='· ' 后又用 innerHTML='<br>' 覆盖，
        // 导致光标在行尾回车时新行只剩 <br>，圆点消失（无序列表不会自动续圆点）。
        // 用不换行空格做间隔：浏览器输入时不会把尾随空格吞掉，视觉上仍是「· 内容」。
        bNext.textContent = BULLET_PREFIX;
        if ((bFrag.textContent || '').length || (bFrag.querySelector && bFrag.querySelector('img, .dn-audio, a, b, strong, i, em, u, span, font'))) {
          bNext.appendChild(bFrag);
        }
        editor.insertBefore(bNext, block.nextSibling);
        setCaretInBlock(bNext, 2);
      }
      scheduleUndoCommit(); scheduleSave(); updateCounts();
      return;
    }

    var whole = AN.nextPrefix(text, rules());
    var prefixLen = AN.leadingNumberLength(text, rules());

    // 光标在编号行行首（编号之前）回车：在上方新增一个空白行（不带编号），本行与后续编号保持不变。
    // 原行若是裸文本节点，先包成 <p>，否则后续重排会忽略它，留着旧编号。
    if (off === 0 && whole && !whole.exitList && prefixLen > 0) {
      if (bare) {
        var wrapped = makeLine(text);
        editor.replaceChild(wrapped, block);
        block = wrapped;
      }
      var blankLine = makeLine('');
      editor.insertBefore(blankLine, block);
      renumberEditor();
      setCaretInBlock(blankLine, 0);
      scheduleUndoCommit();
      scheduleSave(); updateCounts();
      e.preventDefault();
      return;
    }

    // 非编号行：交给浏览器默认换行
    if (!whole) return;
    e.preventDefault();

    if (whole.exitList) {
      // 整行只有编号（编号后没有任何内容）回车：清除编号并留在当前行（退出列表）
      var clean = makeLine('');
      editor.replaceChild(clean, block);
      renumberEditor();
      setCaretInBlock(clean, 0);
    } else if (bare) {
      // 裸文本节点：直接按字符拆分
      var before = text.substring(0, off);
      var after = text.substring(off);
      var line1 = makeLine(before);
      var line2 = makeLine(whole.prefix + after);
      editor.replaceChild(line1, block);
      editor.insertBefore(line2, line1.nextSibling);
      renumberEditor();
      var n1 = AN.leadingNumberLength(blockPlainText(line2), rules());
      setCaretInBlock(line2, Math.min(n1, blockPlainText(line2).length));
    } else {
      // 已包成 <p>/<div> 的行：从光标处拆开。
      // 光标前的留在本行，光标后的内容（含加粗/链接等内联节点）移到下一行并加上新编号；
      // 这样「1.|文字」在编号与文字之间回车会得到「1. 」+「2. 文字」，而不是只往下方加空行。
      var suffixRange = document.createRange();
      suffixRange.setStart(range.startContainer, range.startOffset);
      suffixRange.setEnd(block, block.childNodes.length);
      var frag = suffixRange.extractContents();
      var hasContent = ((frag.textContent || '').length > 0) ||
        (frag.querySelector && !!frag.querySelector('img, .dn-audio, a, b, strong, i, em, u, span, font'));
      var lineNext = document.createElement('p');
      lineNext.textContent = whole.prefix;
      if (hasContent) lineNext.appendChild(frag);
      editor.insertBefore(lineNext, block.nextSibling);
      renumberEditor();
      var n2 = AN.leadingNumberLength(blockPlainText(lineNext), rules());
      setCaretInBlock(lineNext, Math.min(n2, blockPlainText(lineNext).length));
    }
    scheduleUndoCommit();
    scheduleSave();
    updateCounts();
  }

  // 退格修复：新编号行行首退格 = 删除换行；非空编号行行首退格 = 先取消编号
  function handleBackspace(e) {
    if (e.ctrlKey || e.metaKey || e.altKey) return false;
    if (e.isComposing || e.keyCode === 229) return false;
    var editor = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return false;
    var range = sel.getRangeAt(0);
    if (!range.collapsed || !editor.contains(range.startContainer)) return false;
    var block = blockFromRange(range);
    if (!block) return false;
    // 标题 / 分割线 / 表格内部不参与编号退格逻辑，交还浏览器默认行为
    if (block.nodeType === 1 && (/^H[1-4]$/i.test(block.tagName) || block.tagName === 'HR' || block.tagName === 'TABLE')) return false;
    var bare = block.nodeType === 3;
    var text = blockPlainText(block);
    var off = bare ? range.startOffset : caretOffsetInRange(block, range);
    if (off !== 0) return false;

    var blocks = [];
    Array.prototype.forEach.call(editor.childNodes, function (n) {
      if (n.nodeType === 1 || n.nodeType === 3) blocks.push(n);
    });
    var idx = blocks.indexOf(block);
    var prefixLen = AN.leadingNumberLength(text, rules());
    if (prefixLen === 0) {
      var bpl = bulletPrefixLen(text);
      if (bpl > 0) prefixLen = bpl;
    }
    if (prefixLen > 0) {
      var rest = text.substring(prefixLen);
      if (!rest.trim()) {
        // 空编号行：删除该行（即删掉刚换出来的那一行），光标回到上一行末尾
        if (idx > 0) {
          var prev = blocks[idx - 1];
          editor.removeChild(block);
          renumberEditor();
          setCaretInBlock(prev, blockPlainText(prev).length);
        } else {
          var clean = makeLine('');
          editor.replaceChild(clean, block);
          renumberEditor();
          setCaretInBlock(clean, 0);
        }
      } else {
        // 有内容的编号行：第一次退格先去掉编号，第二次再与上一行合并
        var plain = makeLine(rest);
        editor.replaceChild(plain, block);
        renumberEditor();
        setCaretInBlock(plain, 0);
      }
      e.preventDefault();
      scheduleUndoCommit(); scheduleSave(); updateCounts();
      return true;
    }

    // 普通行行首：与上一行合并（并删掉这个换行）
    if (idx > 0) {
      var prev2 = blocks[idx - 1];
      var prevText = blockPlainText(prev2);
      if (prev2.nodeType === 3) prev2.nodeValue = prevText + text;
      else if (isPlainBlock(prev2)) prev2.textContent = prevText + text;
      else prev2.appendChild(document.createTextNode(text));
      editor.removeChild(block);
      renumberEditor();
      setCaretInBlock(prev2, prevText.length);
      e.preventDefault();
      scheduleUndoCommit(); scheduleSave(); updateCounts();
      return true;
    }
    return false;
  }

  function renumberEditor() {
    var editor = $('editor');
    var blocks = [];
    Array.prototype.forEach.call(editor.childNodes, function (node) {
      if (node.nodeType === 1 && (node.tagName === 'P' || node.tagName === 'DIV')) blocks.push(node);
      else if (node.nodeType === 3 && node.nodeValue !== '') blocks.push(node);
    });
    var lines = blocks.map(function (b) { return blockPlainText(b); });
    var numbered = AN.renumberLines(lines, rules());
    blocks.forEach(function (b, i) {
      if (numbered[i] === lines[i]) return;
      if (b.nodeType === 3) { b.nodeValue = numbered[i]; return; }
      // 纯文本行整行重写；含富内容（链接/图片/音频/字体样式 span）的行只替换行首编号，
      // 不能整行跳过：否则编号计数已经前进、显示文本却仍是旧编号，出现重号与跳号。
      if (isPlainBlock(b)) {
        b.textContent = numbered[i];
        if (!numbered[i]) b.innerHTML = '<br>';
        return;
      }
      var oldPrefixLen = AN.leadingNumberLength(lines[i], rules());
      var newPrefixLen = AN.leadingNumberLength(numbered[i], rules());
      if (oldPrefixLen > 0 && newPrefixLen > 0) {
        replaceBlockNumberPrefix(b, oldPrefixLen, numbered[i].substring(0, newPrefixLen));
      }
    });
  }

  // ---------- 图片 / 纯文本粘贴 ----------
  // 计算多行纯文本粘贴各行应补的编号前缀：空行不打断编号，避免 cur 置空后崩溃
  function pasteNumberPrefixes(seedLine, lines, rs, seedIsCurrentLine) {
    var prefixes = lines.length > 1 ? lines.map(function () { return ''; }) : null;
    if (!prefixes) return prefixes;
    var cur = null, start = 0;
    var w1 = AN.nextPrefix(seedLine, rs);
    if (w1) {
      // 光标所在行可能只是纯编号行（如 "3."），此时 nextPrefix 报 exitList=true，
      // 但第一行填入后该行才完整，续编种子须为 seedLine + lines[0]。
      if (seedIsCurrentLine) { cur = seedLine + lines[0]; start = 1; } // 第一行拼在当前光标所在行
      else if (!w1.exitList) { prefixes[0] = w1.prefix; cur = w1.prefix + lines[0]; start = 1; }
    } else {
      var w2 = AN.nextPrefix(lines[0], rs);
      if (w2 && !w2.exitList) { cur = lines[0]; start = 0; }
    }
    if (cur !== null) {
      for (var i = start; i < lines.length; i++) {
        // Excel 一列单元格复制时常常夹带空行：空行不打断编号延续，也不能把 cur 置空
        if (!lines[i].trim()) continue;
        // 行内已自带编号则原样保留，并作为后续续编的种子，避免重复加编号
        var lead = AN.leadingNumberLength(lines[i], rs);
        if (lead > 0 && lines[i].substring(lead).trim()) { cur = lines[i]; continue; }
        var nx = AN.nextPrefix(cur, rs);
        if (!nx || nx.exitList) break;
        prefixes[i] = nx.prefix;
        cur = nx.prefix + lines[i];
      }
    }
    return prefixes;
  }

  // 无有效光标/选区（如手机端右键粘贴）时追加到末尾，同样延续编号
  function appendPlainTextLines(editor, text) {
    var lines = text.split('\n');
    var rs = rules();
    var seed = editor.lastChild ? blockPlainText(editor.lastChild) : '';
    var prefixes = pasteNumberPrefixes(seed, lines, rs, false);
    var last = null;
    for (var i = 0; i < lines.length; i++) {
      var p = makeLine((prefixes ? prefixes[i] : '') + lines[i]);
      editor.appendChild(p);
      last = p;
    }
    if (last) setCaretInBlock(last, blockPlainText(last).length);
  }

  // 把多行纯文本（如 Excel 多单元格：制表符分列、换行分行）按行插入编辑器
  function insertPlainTextAtCaret(raw) {
    var text = String(raw || '').replace(/\r\n?/g, '\n');
    if (!text) return;
    var editor = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount || !editor.contains(sel.getRangeAt(0).startContainer)) {
      appendPlainTextLines(editor, text);
      return;
    }
    var range = sel.getRangeAt(0);
    if (!range.collapsed) {
      range.deleteContents();
      try { range.collapse(true); } catch (e) { }
      sel.removeAllRanges(); sel.addRange(range);
    }
    var block = blockFromRange(range);
    if (!block) {
      appendPlainTextLines(editor, text);
      return;
    }
    var bare = block.nodeType === 3;
    var full = blockPlainText(block);
    var off = bare ? range.startOffset : caretOffsetInRange(block, range);
    off = Math.max(0, Math.min(off, full.length));
    var before = full.substring(0, off), after = full.substring(off);
    var lines = text.split('\n');
    // 多行纯文本粘贴（如 Excel 多单元格）：每一行换行都按回车编号规则自动延续编号
    var rs = rules();
    var prefixes = pasteNumberPrefixes(full, lines, rs, true);
    var created = [];
    for (var i = 0; i < lines.length; i++) {
      var part = (i === 0 ? before : (prefixes ? prefixes[i] : '')) + lines[i] + (i === lines.length - 1 ? after : '');
      var p = makeLine(part);
      editor.insertBefore(p, block);
      created.push(p);
    }
    editor.removeChild(block);
    if (!editor.firstChild) editor.appendChild(makeLine(''));
    // 列表中间粘贴时，后续同规则编号自动顺延（末尾粘贴不重排，保留用户手写起始号）
    var lastP = created[created.length - 1];
    if (prefixes && (lastP.nextSibling || (after && after.trim()))) renumberEditor();
    var lastPrefixLen = prefixes ? AN.leadingNumberLength(blockPlainText(lastP), rs) : 0;
    var caretOff = (lines.length === 1 ? before.length : lastPrefixLen) + lines[lines.length - 1].length;
    setCaretInBlock(lastP, caretOff);
  }

  function handlePaste(e) {
    var cd = e.clipboardData;
    if (!cd) return;
    // 表格单元格内粘贴：按纯文本插入当前单元格，避免破坏表格结构
    var pasteSel = window.getSelection();
    if (pasteSel && pasteSel.rangeCount) {
      var pn = pasteSel.getRangeAt(0).startContainer;
      pn = pn.nodeType === 3 ? pn.parentElement : pn;
      if (pn && pn.closest && pn.closest('td, th')) {
        e.preventDefault();
        var ptext = cd.getData('text/plain') || '';
        if (ptext) {
          try { document.execCommand('insertText', false, ptext.replace(/\r\n?/g, '\n')); } catch (err) { }
          scheduleUndoCommit(); scheduleSave(); updateCounts();
        }
        return;
      }
    }
    var text = cd.getData('text/plain') || '';
    var html = cd.getData('text/html') || '';
    // Excel / WPS 表格或网页富文本列表复制：一律按多行纯文本粘贴并延续编号，
    // 且必须先于 image/* 判定：部分浏览器/办公软件会同时提供位图，否则会贴成图片。
    var htmlBlocks = /<table\b|<tr\b|<td\b|<th\b|urn:schemas-microsoft-com:office:excel|ProgId.*Excel/i.test(html) ||
                    (html.match(/<p\b|<div\b|<li\b|<br\s*\/?>/gi) || []).length >= 2;
    var textMultiline = /\t/.test(text) || /\n/.test(text.replace(/\s+$/, ''));
    if (htmlBlocks && !textMultiline && html) {
      // 剪贴板只有 HTML 块时提取分行纯文本，避免浏览器默认富文本粘贴丢掉自动编号
      var parsed = new DOMParser().parseFromString(html, 'text/html');
      var raw = parsed.body.innerHTML
        .replace(/<br\s*\/?>/gi, '\u0001')
        .replace(/<\/?(p|div|li|tr|h[1-6])\b[^>]*>/gi, '\n')
        .replace(/<\/t[dh]>/gi, '\t')
        .replace(/\n{2,}/g, '\n')
        .replace(/\u0001/g, '\n');
      var tmp = document.createElement('div');
      tmp.innerHTML = raw;
      text = (tmp.textContent || '').replace(/\r\n?/g, '\n').replace(/^\n+|\n+$/g, '');
      textMultiline = /\t/.test(text) || /\n/.test(text.replace(/\s+$/, ''));
    }
    if (text && (htmlBlocks || textMultiline)) {
      e.preventDefault();
      insertPlainTextAtCaret(text);
      scheduleUndoCommit(); scheduleSave(); updateCounts();
      return;
    }
    var items = cd.items;
    if (items) {
      for (var i = 0; i < items.length; i++) {
        if (items[i].type.indexOf('image/') === 0) {
          e.preventDefault();
          var file = items[i].getAsFile();
          var reader = new FileReader();
          reader.onload = function (ev) {
            var img = document.createElement('img');
            img.src = ev.target.result;
            img.style.maxWidth = '100%';
            insertNode(img);
            renderAllAudioBars();
            scheduleUndoCommit(); scheduleSave(); updateCounts();
          };
          reader.readAsDataURL(file);
          return;
        }
      }
    }
    if (!text) return;
    // 纯文本 URL/邮箱自动转超链接
    if (/^(https?:\/\/|www\.|[\w.+-]+@[\w-]+\.[\w.]+)\s*$/i.test(text.trim())) {
      e.preventDefault();
      var a = document.createElement('a');
      var url = text.trim();
      a.href = /^https?:\/\//i.test(url) ? url : (/^www\./i.test(url) ? 'https://' + url : 'mailto:' + url);
      a.textContent = url;
      a.target = '_blank'; a.rel = 'noopener';
      insertNode(a);
      scheduleUndoCommit(); scheduleSave(); updateCounts();
    }
  }
  function insertNode(node) {
    var editor = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount || !editor.contains(sel.getRangeAt(0).startContainer)) {
      var p = editor.lastElementChild;
      if (!p || !/^(P|DIV)$/i.test(p.tagName)) { p = makeLine(''); editor.appendChild(p); }
      p.appendChild(node);
      var r2 = document.createRange(); r2.selectNodeContents(p); r2.collapse(false);
      sel.removeAllRanges(); sel.addRange(r2);
      return;
    }
    var range = sel.getRangeAt(0);
    // 空行占位 <br>：插入媒体前把占位换行清掉，避免媒体后面多空一行
    if (range.startContainer.nodeType === 1 && range.startContainer.childNodes.length === 1 &&
        range.startContainer.firstChild.nodeName === 'BR') {
      range.startContainer.removeChild(range.startContainer.firstChild);
    }
    range.deleteContents();
    range.insertNode(node);
    range.setStartAfter(node); range.collapse(true);
    sel.removeAllRanges(); sel.addRange(range);
  }

  // ---------- 音频条 ----------
  function fmtAudioTime(t) {
    if (!isFinite(t) || t < 0) return '0:00';
    var m = Math.floor(t / 60), s = Math.floor(t % 60);
    return m + ':' + (s < 10 ? '0' : '') + s;
  }
  function hydrateAudioBar(el) {
    if (!el || el._dnReady) return;
    var src = el.getAttribute('data-src') || '';
    if (!src) return;
    el._dnReady = true;
    el.setAttribute('contenteditable', 'false');
    el.innerHTML = '';
    var name = el.getAttribute('data-name') || '音频';
    var play = document.createElement('button');
    play.type = 'button'; play.className = 'dn-audio-play'; play.textContent = '▶'; play.title = '播放 / 暂停';
    var info = document.createElement('span');
    info.className = 'dn-audio-name'; info.textContent = '🎵 ' + name;
    var range = document.createElement('input');
    range.type = 'range'; range.className = 'dn-audio-seek'; range.min = '0'; range.max = '1000'; range.value = '0';
    var time = document.createElement('span');
    time.className = 'dn-audio-time'; time.textContent = '0:00';
    var rm = document.createElement('button');
    rm.type = 'button'; rm.className = 'dn-audio-del'; rm.textContent = '✕'; rm.title = '删除音频';
    el.appendChild(play); el.appendChild(info); el.appendChild(range); el.appendChild(time); el.appendChild(rm);

    var audio = new Audio();
    audio.preload = 'metadata';
    audio.src = src;
    el._dnAudio = audio;
    var dragging = false;
    play.addEventListener('mousedown', function (ev) { ev.preventDefault(); });
    play.addEventListener('click', function (ev) {
      ev.preventDefault(); ev.stopPropagation();
      if (state.activeAudio && state.activeAudio !== audio) {
        try { state.activeAudio.pause(); } catch (e) { }
      }
      if (audio.paused) {
        audio.play().catch(function () { toast('无法播放该音频'); });
      } else audio.pause();
    });
    audio.addEventListener('play', function () {
      if (state.activeAudio && state.activeAudio !== audio) { try { state.activeAudio.pause(); } catch (e) { } }
      state.activeAudio = audio;
      play.textContent = '⏸';
    });
    audio.addEventListener('pause', function () { play.textContent = '▶'; });
    audio.addEventListener('ended', function () { play.textContent = '▶'; range.value = '0'; time.textContent = '0:00'; });
    audio.addEventListener('loadedmetadata', function () {
      time.textContent = fmtAudioTime(audio.duration);
    });
    audio.addEventListener('timeupdate', function () {
      if (!dragging && audio.duration && isFinite(audio.duration)) {
        range.value = Math.round(audio.currentTime / audio.duration * 1000);
      }
      time.textContent = fmtAudioTime(audio.currentTime);
    });
    range.addEventListener('input', function () {
      dragging = true;
      var d = audio.duration;
      if (d && isFinite(d)) {
        var nt = (parseInt(range.value, 10) / 1000) * d;
        try { audio.currentTime = nt; } catch (e) { }
        time.textContent = fmtAudioTime(nt);
      }
    });
    range.addEventListener('change', function () { dragging = false; });
    range.addEventListener('pointerup', function () { dragging = false; });
    range.addEventListener('pointercancel', function () { dragging = false; });
    rm.addEventListener('mousedown', function (ev) { ev.preventDefault(); });
    rm.addEventListener('click', function (ev) {
      ev.preventDefault(); ev.stopPropagation();
      try { audio.pause(); } catch (e) { }
      if (el.parentNode) el.parentNode.removeChild(el);
      scheduleUndoCommit(); scheduleSave(); updateCounts();
    });
  }
  function renderAllAudioBars(root) {
    var scope = root || $('editor');
    if (!scope || !scope.querySelectorAll) return;
    if (scope.classList && scope.classList.contains('dn-audio')) hydrateAudioBar(scope);
    Array.prototype.forEach.call(scope.querySelectorAll('.dn-audio'), hydrateAudioBar);
  }
  function insertAudioSpan(dataUri, name) {
    var span = document.createElement('span');
    span.className = 'dn-audio';
    span.setAttribute('contenteditable', 'false');
    span.setAttribute('data-src', dataUri);
    span.setAttribute('data-name', name || '音频');
    insertNode(span);
    hydrateAudioBar(span);
    scheduleUndoCommit(); scheduleSave(); updateCounts();
  }

  // ---------- 超链接自动识别（输入时） ----------
  function autoLinkCurrentBlock() {
    var block = getCaretBlock();
    if (!block) return;
    // 只处理纯文本块，避免破坏已有链接/图片
    if (block.querySelector('a, img')) return;
    var text = blockText(block);
    var re = /(https?:\/\/[^\s]+|www\.[^\s]+|[\w.+-]+@[\w-]+\.[\w.]+)/g;
    if (!re.test(text)) return;
    re.lastIndex = 0;
    var html = escapeHtml(text).replace(re, function (m) {
      var url = /^https?:\/\//i.test(m) ? m : (/^www\./i.test(m) ? 'https://' + m : 'mailto:' + m);
      return '<a href="' + escapeHtml(url) + '" target="_blank" rel="noopener">' + m + '</a>';
    });
    block.innerHTML = html;
  }

  // ---------- 右键菜单 ----------
  function showContextMenu(e) {
    e.preventDefault();
    var sel = window.getSelection();
    state.ctxLink = null;
    state.ctxRange = null;
    if (sel && sel.rangeCount) {
      state.ctxRange = sel.getRangeAt(0).cloneRange();
      var node = sel.getRangeAt(0).startContainer;
      if (node.nodeType === 3) node = node.parentNode;
      var a = node.closest ? node.closest('a') : null;
      if (a) state.ctxLink = a;
    }
    var menu = $('contextMenu');
    menu.style.display = 'block';
    var x = Math.min(e.clientX, window.innerWidth - 170);
    var y = Math.min(e.clientY, window.innerHeight - 260);
    menu.style.left = x + 'px'; menu.style.top = y + 'px';
  }
  function hideContextMenu() { $('contextMenu').style.display = 'none'; }

  // ---------- 速记笔记右键：调整时间 / 删除 ----------
  function showDateContextMenu(x, y, key) {
    var menu = $('dateContextMenu');
    state.dateCtxKey = key;
    menu.style.display = 'block';
    menu.style.left = Math.min(x, window.innerWidth - 170) + 'px';
    menu.style.top = Math.min(y, window.innerHeight - 120) + 'px';
  }
  function hideDateContextMenu() { $('dateContextMenu').style.display = 'none'; }

  function doDeleteNoteItem(key, pwd) {
    post('/api/note/delete', { key: key, password: pwd || '' }).then(function (r) {
      if (r && r.error === 'password_required') { toast('密码错误，删除已取消'); return; }
      return loadDates().then(function () {
        if (state.current === key) switchDate(todayStr());
        else renderDates();
        toast('已删除 ' + key);
      });
    }).catch(function (e) { toast('删除失败：' + e.message); });
  }
  function deleteNoteItem(key) {
    if (!key) return;
    confirm('确定删除「' + key + '」吗？此操作不可撤销。', function () {
      api('/api/note?date=' + encodeURIComponent(key)).then(function (info) {
        if (info && info.locked && info.cipher) {
          askPasswordVerify('删除加密速记 ' + key, '这篇速记已单独加密，请输入密码确认删除',
            function (pwd) { decryptItem(pwd, info.cipher); return true; },
            function (pwd) { if (pwd !== null) doDeleteNoteItem(key, pwd); });
        } else doDeleteNoteItem(key, '');
      }).catch(function (e) { toast('删除失败：' + e.message); });
    });
  }

  function openMoveTime(key) {
    if (!key) return;
    state.dateCtxKey = key;
    $('moveTimeTip').textContent = '当前：' + key + '。选择新的日期，笔记将移动到该日期下。';
    $('moveTimeDate').value = key.substring(0, 10);
    $('moveTimePanel').style.display = 'flex';
  }
  function closeMoveTime() { $('moveTimePanel').style.display = 'none'; }
  function doMoveTime() {
    var key = state.dateCtxKey;
    var date = $('moveTimeDate').value;
    if (!key || !/^\d{4}-\d{2}-\d{2}$/.test(date)) { toast('请选择有效日期'); return; }
    if (date === key.substring(0, 10)) { closeMoveTime(); return; }
    if (state.dirty) saveNow();
    post('/api/note/move', { key: key, date: date }).then(function (r) {
      closeMoveTime();
      return loadDates().then(function () {
        if (state.current === key) switchDate(r.key);
        else renderDates();
        toast('已调整到 ' + r.key);
      });
    }).catch(function (e) { toast('调整失败：' + e.message); });
  }

  function contextAction(act) {
    hideContextMenu();
    var editor = $('editor');
    if (act === 'undo') { doUndo(); return; }
    else if (act === 'redo') { doRedo(); return; }
    else if (act === 'bold') {
      // 点击菜单项会让编辑器失焦、选区丢失，用右键时保存的 range 恢复后再加粗
      var sel = window.getSelection();
      if (state.ctxRange && sel) { sel.removeAllRanges(); sel.addRange(state.ctxRange); }
      $('editor').focus();
      document.execCommand('bold'); scheduleUndoCommit();
    }
    else if (act === 'copy') { document.execCommand('copy'); }
    else if (act === 'paste') {
      if (navigator.clipboard && navigator.clipboard.readText) {
        navigator.clipboard.readText().then(function (t) {
          if (!t) return;
          editor.focus();
          restoreSelection(state.ctxRange);
          insertPlainTextAtCaret(t);
          scheduleUndoCommit(); scheduleSave(); updateCounts();
        }).catch(function () { toast('请使用 Ctrl+V 粘贴'); });
      } else toast('请使用 Ctrl+V 粘贴');
    }
    else if (act === 'unlink') {
      if (state.ctxLink) {
        var a = state.ctxLink;
        var txt = document.createTextNode(a.textContent);
        a.parentNode.replaceChild(txt, a);
        scheduleSave();
      } else toast('请右键点击一个超链接');
    }
    else if (act === 'continue' || act === 'restart') {
      // 点击右键菜单项时焦点/选区可能已经离开编辑器，必须用右键当时保存的 range。
      var sel = window.getSelection();
      var range = state.ctxRange || (sel && sel.rangeCount ? sel.getRangeAt(0) : null);
      var block = blockFromRange(range);
      if (!block) { toast('请先在正文里右键点击要重排的那一行'); return; }
      var offset = caretOffsetInRange(block, range);
      var blocks = [];
      Array.prototype.forEach.call(editor.childNodes, function (n) {
        if (n.nodeType === 1 || n.nodeType === 3) blocks.push(n);
      });
      var idx = blocks.indexOf(block);
      if (idx < 0) return;
      var lines = blocks.map(blockText);
      var numbered = AN.setNumberAt(lines, rules(), idx, act === 'restart');
      var changed = false;
      blocks.forEach(function (b, i) {
        if (numbered[i] !== lines[i]) {
          var fresh = makeLine(numbered[i]);
          editor.replaceChild(fresh, b);
          blocks[i] = fresh;
          changed = true;
        }
      });
      if (changed) {
        setCaret(blocks[idx], offset);
        scheduleSave(); updateCounts();
      }
    }
  }

  // ---------- 单独加密：当前速记 / 便签 ----------
  function currentSticky() {
    var st = null;
    state.stickies.forEach(function (x) { if (x.id === state.currentStickyId) st = x; });
    return st;
  }
  function persistStickiesToast(msg) {
    post('/api/stickies', { stickies: state.stickies, updated: localIso() }).then(function (r) {
      if (r && r.updated) state.lastStickiesUpdated = r.updated;
      renderStickyList(); updateLockBtn();
      if (msg) toast(msg);
    }).catch(function () { toast('保存失败，请稍后重试'); });
  }
  function toggleCurrentLock() {
    if (state.appLocked) return;
    if (state.currentStickyId) {
      var st = currentSticky();
      if (!st) return;
      if (st.locked) {
        if (state.stickyPasswords[st.id]) {
          confirm('取消加密便签「' + st.name + '」？将移除密码保护，内容以明文保存。', function () {
            delete state.stickyPasswords[st.id];
            delete state.stickyLeftAt[st.id];
            st.locked = false; st.cipher = '';
            st.html = cleanEditorHtml();
            st.text = editorPlainText();
            st.updated = localIso();
            state.savedSig = sigOf(st.html, st.text, false);
            state.dirty = false;
            setSaveState('已保存');
            persistStickiesToast('已取消加密');
          });
        } else {
          askPassword('解锁便签「' + st.name + '」', '请输入密码解锁', function (pwd) {
            if (pwd === null) return;
            try {
              var d = decryptItem(pwd, st.cipher || '');
              state.stickyPasswords[st.id] = pwd;
              delete state.stickyLeftAt[st.id];
              finishOpenStickyUI(st, d.html, null);
              toast('已解锁');
            } catch (e) { toast('密码错误，请重试'); }
          });
        }
        return;
      }
      askNewPassword('加密便签「' + st.name + '」', function (pwd) {
        if (!pwd) return;
        var html = cleanEditorHtml(), text = editorPlainText();
        try {
          st.cipher = encryptItem(pwd, html, text);
        } catch (e) { toast('加密失败：' + e.message); return; }
        st.locked = true; st.html = ''; st.text = '';
        st.updated = localIso();
        state.savedSig = sigOf(html, text, true);
        state.stickyPasswords[st.id] = pwd;
        delete state.stickyLeftAt[st.id];
        state.dirty = false;
        setSaveState('已加密');
        persistStickiesToast('已加密，之后打开需要输入密码');
      });
      return;
    }
    if (!state.current) return;
    var key = state.current;
    if (state.noteLocked) {
      if (state.noteUnlocked) {
        confirm('取消加密这篇速记？将移除密码保护，内容以明文保存。', function () {
          if (state.current !== key) return;
          state.noteLocked = false; state.noteUnlocked = false; state.notePassword = null;
          delete state.notePasswords[key];
          delete state.noteLeftAt[key];
          state.dirty = true;
          saveNow(); updateLockBtn();
          toast('已取消加密');
        });
      } else {
        api('/api/note?date=' + encodeURIComponent(key)).then(function (r) {
          if (!r.locked) return;
          unlockNoteLoop(key, r);
        });
      }
      return;
    }
    askNewPassword('加密速记 ' + key, function (pwd) {
      if (!pwd || state.current !== key) return;
      var html = cleanEditorHtml(), text = editorPlainText();
      try { encryptItem(pwd, html, text); } catch (e) { toast('加密失败：' + e.message); return; }
      state.noteLocked = true; state.noteUnlocked = true; state.notePassword = pwd;
      state.notePasswords[key] = pwd;
      delete state.noteLeftAt[key];
      state.dirty = true;
      saveNow(); updateLockBtn();
      toast('已加密，之后打开需要输入密码');
    });
  }

  // ---------- 数据备份（.dnbak，与 Windows 端通用） ----------
  function setBackupStatus(msg) {
    var el = $('backupStatus');
    if (el) el.textContent = msg || '';
  }
  function exportBackup() {
    setBackupStatus('正在生成备份…');
    api('/api/backup/export').then(function (data) {
      if (!data || data.format !== 'dailynote-backup') throw new Error('备份数据无效');
      var blob = new Blob([JSON.stringify(data)], { type: 'application/json;charset=utf-8' });
      var d = new Date();
      function pad(n) { return String(n).padStart(2, '0'); }
      var fname = '每日速记备份_' + d.getFullYear() + pad(d.getMonth() + 1) + pad(d.getDate()) + '_' + pad(d.getHours()) + pad(d.getMinutes()) + '.dnbak';
      var a = document.createElement('a');
      a.href = URL.createObjectURL(blob);
      a.download = fname;
      document.body.appendChild(a); a.click();
      setTimeout(function () { URL.revokeObjectURL(a.href); a.remove(); }, 1500);
      setBackupStatus('已导出：' + fname + '（' + (data.notes || []).length + ' 篇速记、' + (data.stickies || []).length + ' 个便签、' + (data.todos || []).length + ' 个待办页）');
      toast('备份已导出');
    }).catch(function (e) { setBackupStatus('导出失败：' + e.message); toast('导出失败'); });
  }
  function importBackupFile(file) {
    if (!file) return;
    setBackupStatus('正在读取备份文件…');
    var reader = new FileReader();
    reader.onload = function () {
      var data;
      try { data = JSON.parse(String(reader.result || '')); }
      catch (e) { setBackupStatus('导入失败：文件不是有效的备份'); toast('备份文件无效'); return; }
      if (!data || data.format !== 'dailynote-backup') { setBackupStatus('导入失败：不是每日速记备份文件'); toast('备份文件无效'); return; }
      if (state.dirty) saveNow();
      post('/api/backup/import', data).then(function (r) {
        if (!r || !r.ok) throw new Error((r && r.error) || '导入失败');
        setBackupStatus('导入完成：新增 ' + (r.added || 0) + ' 篇，更新 ' + (r.updated || 0) + ' 篇，跳过 ' + (r.skipped || 0) + ' 篇');
        toast('备份导入完成');
        return loadDates().then(function () {
          renderDates();
          return loadStickies();
        }).then(function () {
          return loadTodos();
        }).then(function () {
          if (state.currentStickyId) {
            var st = currentSticky();
            if (st) { openSticky(st.id); return; }
          }
          return switchDate(state.current || todayStr());
        });
      }).catch(function (e) { setBackupStatus('导入失败：' + e.message); toast('导入失败'); });
    };
    reader.readAsText(file, 'utf-8');
  }

  // ---------- 设置 ----------
  function loadDataDir() {
    api('/api/data-dir').then(function (d) {
      var label = d.private || d.current || '当前账号专属';
      $('curDataDir').textContent = label;
      $('curDataDir').title = label;
      var share = d.share || '';
      $('curShareDir').textContent = share ? (share + '（文件名前缀：' + (d.share_prefix || ((d.creator || '') + '_')) + '）') : '未启用';
      $('curShareDir').title = share;
      var sel = $('dirSelect');
      sel.innerHTML = '<option value="">（不启用共享同步）</option>';
      var found = false;
      (d.dirs || []).forEach(function (dir) {
        var opt = document.createElement('option');
        opt.value = dir; opt.textContent = dir;
        if (dir === d.share_base) { opt.selected = true; found = true; }
        sel.appendChild(opt);
      });
      if (d.share_base && !found) {
        var cur = document.createElement('option');
        cur.value = d.share_base; cur.textContent = d.share_base; cur.selected = true;
        sel.appendChild(cur);
      }
    });
    api('/api/access-key').then(function (k) {
      var el = $('curAccessKey');
      if (!el) return;
      if (k && k.key) {
        el.textContent = k.key;
        el.title = '本账号（' + (k.creator || '') + '）专属 24 位访问密钥；在 Windows 端 设置 → 存储 填写相同密钥后才会识别加载本账号的速记与便签';
      } else {
        el.textContent = '获取失败';
      }
    }).catch(function () {
      var el = $('curAccessKey');
      if (el) el.textContent = '获取失败';
    });
  }

  function fallbackCopyText(text) {
    try {
      var ta = document.createElement('textarea');
      ta.value = text;
      ta.style.position = 'fixed';
      ta.style.opacity = '0';
      document.body.appendChild(ta);
      ta.select();
      var ok = document.execCommand('copy');
      document.body.removeChild(ta);
      return ok;
    } catch (e) { return false; }
  }

  function copyAccessKey() {
    var el = $('curAccessKey');
    var key = el ? (el.textContent || '').trim() : '';
    if (!key || key === '加载中…' || key === '获取失败') { toast('密钥尚未加载，请稍后重试'); return; }
    function done(ok) { toast(ok ? '已复制访问密钥，粘贴到 Windows 端 设置 → 存储 → 访问密钥' : '复制失败，请长按或手动选择复制'); }
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(key).then(function () { done(true); }).catch(function () { done(fallbackCopyText(key)); });
    } else {
      done(fallbackCopyText(key));
    }
  }
  function copyWinDownload() {
    var a = $('winDownloadLink');
    var url = a ? (a.href || a.textContent || '').trim() : '';
    if (!url) { toast('未获取到下载地址'); return; }
    function done(ok) { toast(ok ? '已复制 Windows 端下载地址' : '复制失败，请长按或手动选择复制'); }
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(url).then(function () { done(true); }).catch(function () { done(fallbackCopyText(url)); });
    } else {
      done(fallbackCopyText(url));
    }
  }
  function copyFeedbackLink() {
    var a = $('feedbackLink');
    var url = a ? (a.href || a.textContent || '').trim() : '';
    if (!url) { toast('未获取到反馈地址'); return; }
    function done(ok) { toast(ok ? '已复制反馈地址' : '复制失败，请长按或手动选择复制'); }
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(url).then(function () { done(true); }).catch(function () { done(fallbackCopyText(url)); });
    } else {
      done(fallbackCopyText(url));
    }
  }
  // ---------- 意见反馈（直接提交到 GitHub Issues） ----------
  var FEEDBACK_DEFAULT_REPO = 'Hxv1999/DailyNoteWPF';
  var FEEDBACK_VERSION = '1.0.14';
  var feedbackInfo = { direct: false, repo: FEEDBACK_DEFAULT_REPO, version: FEEDBACK_VERSION };
  var feedbackSubmitting = false;
  var feedbackSubmitted = false;

  function feedbackTypeLabel(v) {
    return v === 'feature' ? '功能建议' : (v === 'other' ? '其他' : '问题反馈');
  }
  function feedbackCurrentType() {
    var b = document.querySelector('#feedbackTypeSeg button.active');
    return b ? (b.getAttribute('data-v') || 'bug') : 'bug';
  }
  function fbSetMsg(text, kind, issueUrl, issueNumber) {
    var el = $('feedbackMsg');
    if (!el) return;
    el.className = 'fb-msg' + (kind ? ' ' + kind : '');
    el.textContent = '';
    if (text) el.appendChild(document.createTextNode(text));
    if (issueUrl && /^https:\/\/github\.com\//.test(issueUrl)) {
      el.appendChild(document.createTextNode(' '));
      var a = document.createElement('a');
      a.href = issueUrl; a.target = '_blank'; a.rel = 'noopener';
      a.textContent = issueNumber ? ('查看 Issue #' + issueNumber) : '查看这条反馈';
      el.appendChild(a);
    }
  }
  function feedbackUpdateIntro() {
    var el = $('feedbackIntro');
    if (!el) return;
    el.textContent = feedbackInfo.direct
      ? '填写后直接提交到作者的 GitHub Issues，无需注册或登录 GitHub；带 * 为必填，请勿填写密码等敏感信息。'
      : '当前未配置免登录提交通道：提交时会自动在浏览器打开已填好的 GitHub 新建 Issue 页面（需登录 GitHub 后点提交），也可以直接复制内容发给作者。带 * 为必填。';
  }
  function feedbackRefreshInfo() {
    api('/api/feedback').then(function (d) {
      if (d && typeof d === 'object') {
        feedbackInfo.direct = !!d.direct;
        feedbackInfo.repo = d.repo || FEEDBACK_DEFAULT_REPO;
        feedbackInfo.version = d.version || FEEDBACK_VERSION;
      }
      feedbackUpdateIntro();
    }).catch(function () { feedbackUpdateIntro(); });
  }
  function feedbackFullTitle(type, title, desc) {
    var t = (title || '').trim();
    if (!t) {
      var first = ((desc || '').trim().split('\n')[0] || '').trim();
      t = first.length > 24 ? first.slice(0, 24) + '…' : first;
    }
    if (!t) t = '未填写标题';
    var full = '[' + feedbackTypeLabel(type) + '] ' + t;
    return full.length > 120 ? full.slice(0, 120) : full;
  }
  function feedbackBuildMeta() {
    var chk = $('feedbackDiag');
    if (!chk || !chk.checked) return '';
    var d = new Date();
    function pad(n) { return n < 10 ? '0' + n : '' + n; }
    var stamp = d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate()) + ' ' +
      pad(d.getHours()) + ':' + pad(d.getMinutes()) + ':' + pad(d.getSeconds());
    var ver = feedbackInfo.version || FEEDBACK_VERSION;
    var ua = navigator.userAgent || '';
    var scr = (screen && screen.width ? screen.width + '×' + screen.height : '');
    return '应用版本：' + ver + '（飞牛 Web 版）\n系统/浏览器：' + ua + (scr ? '\n屏幕：' + scr : '') + '\n时间：' + stamp;
  }
  function feedbackBuildBody(payload) {
    var lines = ['### 反馈类型', feedbackTypeLabel(payload.type), '', '### 详细描述', payload.description, ''];
    if (payload.contact) lines = lines.concat(['### 联系方式', payload.contact, '']);
    if (payload.meta) lines = lines.concat(['### 环境信息', '```', payload.meta, '```', '']);
    lines = lines.concat(['---', '*通过「每日速记」飞牛端内置反馈窗口提交*']);
    return lines.join('\n');
  }
  function feedbackReadForm() {
    var type = feedbackCurrentType();
    var title = ($('feedbackTitle').value || '').trim();
    var desc = ($('feedbackDesc').value || '').trim();
    var contact = ($('feedbackContact').value || '').trim();
    return { type: type, title: title, description: desc, contact: contact, meta: feedbackBuildMeta(), website: '' };
  }
  function feedbackBuildPrefillUrl(payload) {
    var repo = feedbackInfo.repo || FEEDBACK_DEFAULT_REPO;
    var desc = payload.description || '';
    if (desc.length > 1500) desc = desc.slice(0, 1500) + '\n\n…（内容过长已截断）';
    var bodyPayload = { type: payload.type, description: desc, contact: payload.contact, meta: payload.meta };
    return 'https://github.com/' + repo + '/issues/new?title=' +
      encodeURIComponent(feedbackFullTitle(payload.type, payload.title, payload.description)) +
      '&body=' + encodeURIComponent(feedbackBuildBody(bodyPayload));
  }
  function feedbackValidate() {
    var payload = feedbackReadForm();
    if (payload.description.length < 2) {
      fbSetMsg('请先填写详细描述（至少 2 个字）。', 'err');
      try { $('feedbackDesc').focus(); } catch (e) { }
      return null;
    }
    return payload;
  }
  function feedbackResetSubmitted() {
    if (feedbackSubmitting || !feedbackSubmitted) return;
    feedbackSubmitted = false;
    var btn = $('feedbackSubmit');
    if (btn) { btn.disabled = false; btn.textContent = '提交反馈'; }
    fbSetMsg('', '');
  }
  function feedbackSetBusy(busy) {
    feedbackSubmitting = busy;
    var ids = ['feedbackSubmit', 'feedbackCopy', 'feedbackGithub', 'feedbackClose'];
    ids.forEach(function (id) { var el = $(id); if (el) el.disabled = busy; });
    var btn = $('feedbackSubmit');
    if (btn) btn.textContent = busy ? '提交中…' : (feedbackSubmitted ? '已提交' : '提交反馈');
  }
  function openFeedback() {
    var panel = $('feedbackPanel');
    if (!panel) return;
    panel.style.display = 'flex';
    fbSetMsg('', '');
    feedbackUpdateIntro();
    feedbackRefreshInfo();
    var desc = $('feedbackDesc');
    if (desc) { $('feedbackCount').textContent = desc.value.length + ' / 2000'; }
    if (!('ontouchstart' in window)) setTimeout(function () { try { desc.focus(); } catch (e) { } }, 80);
  }
  function closeFeedback() {
    if (feedbackSubmitting) return;
    var panel = $('feedbackPanel');
    if (panel) panel.style.display = 'none';
  }
  function feedbackSubmit() {
    if (feedbackSubmitting) return;
    var payload = feedbackValidate();
    if (!payload) return;
    feedbackSubmitted = false;
    feedbackSetBusy(true);
    fbSetMsg('正在提交到 GitHub…', '');
    api('/api/feedback', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    }).then(function (d) {
      feedbackSetBusy(false);
      if (d && d.ok) {
        feedbackSubmitted = true;
        var btn = $('feedbackSubmit');
        if (btn) { btn.textContent = '已提交'; btn.disabled = true; }
        var txt = d.issue_number ? ('反馈已提交到 GitHub Issues（#' + d.issue_number + '），感谢你的反馈！') : '反馈已提交到 GitHub Issues，感谢你的反馈！';
        fbSetMsg(txt, 'ok', d.issue_url, d.issue_number);
        toast('反馈已提交，感谢你的反馈');
        return;
      }
      if (d && d.fallback) {
        fbSetMsg('当前未配置免登录提交通道，已为你生成反馈内容；正在打开 GitHub 新建页面，如未弹出请点「在 GitHub 网页提交」。', '');
        try { window.open(feedbackBuildPrefillUrl(payload), '_blank'); } catch (e) { }
        return;
      }
      var err = (d && d.error) ? d.error : '提交失败，请稍后重试';
      fbSetMsg(err + '。也可以点「在 GitHub 网页提交」或「复制内容」。', 'err');
    }).catch(function () {
      feedbackSetBusy(false);
      fbSetMsg('提交失败，请检查网络后重试；也可以点「在 GitHub 网页提交」或「复制内容」。', 'err');
    });
  }
  function feedbackOpenGithub() {
    var payload = feedbackValidate();
    if (!payload) return;
    var url = feedbackBuildPrefillUrl(payload);
    var w = window.open(url, '_blank');
    if (w) { try { w.opener = null; } catch (e) { } }
    else { location.href = url; return; }
    fbSetMsg('已在浏览器打开 GitHub 新建 Issue 页面：确认标题和内容后点击 Create issue 即可（需登录 GitHub）。', '');
  }
  function feedbackCopy() {
    var payload = feedbackValidate();
    if (!payload) return;
    var text = '【' + feedbackTypeLabel(payload.type) + '】' + feedbackFullTitle(payload.type, payload.title, payload.description) +
      '\n\n' + feedbackBuildBody(payload);
    function done(ok) {
      if (ok) fbSetMsg('已复制反馈内容，可以粘贴到 GitHub Issues 或发给作者。', 'ok');
      else fbSetMsg('复制失败，请长按手动选择输入框中的文字复制。', 'err');
    }
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(function () { done(true); }).catch(function () { done(fallbackCopyText(text)); });
    } else {
      done(fallbackCopyText(text));
    }
  }
  // ---------- 手机端设置：默认显示分组列表，点击分组进入详细设置 ----------
  function buildSettingsIndex() {
    var idx = $('settingsGroupIndex');
    if (!idx) return;
    idx.innerHTML = '<div class="set-index-head">设置</div>';
    Array.prototype.forEach.call(document.querySelectorAll('#settingsPanel .set-group'), function (g) {
      var key = g.getAttribute('data-group') || '';
      var titleEl = g.querySelector('.set-group-title');
      var title = titleEl ? titleEl.textContent.trim() : '';
      var desc = g.getAttribute('data-desc') || '';
      var btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'set-index-item';
      btn.setAttribute('data-group', key);
      btn.innerHTML = '<span class="set-index-text"><span class="set-index-title">' + escapeHtml(title) +
        '</span><span class="set-index-desc">' + escapeHtml(desc) + '</span></span><span class="set-index-arrow">›</span>';
      btn.addEventListener('click', function () { haptic(8); showSettingsGroup(key); });
      idx.appendChild(btn);
    });
  }
  function applySettingsMobileView(mode, key) {
    var panel = $('settingsPanel');
    if (!panel) return;
    panel.classList.toggle('mobile-index', mode === 'index');
    panel.classList.toggle('mobile-detail', mode === 'detail');
    Array.prototype.forEach.call(panel.querySelectorAll('.set-group'), function (g) {
      g.classList.toggle('active-group', mode === 'detail' && g.getAttribute('data-group') === key);
    });
    if (mode === 'detail') {
      var g = panel.querySelector('.set-group[data-group="' + key + '"]');
      var t = g && g.querySelector('.set-group-title');
      if ($('settingsDetailTitle')) $('settingsDetailTitle').textContent = t ? t.textContent.trim() : '';
    }
    var body = panel.querySelector('.modal-body');
    if (body) body.scrollTop = 0;
  }
  function showSettingsGroup(key) {
    state.settingsGroup = key;
    applySettingsMobileView('detail', key);
  }
  function showSettingsIndex() {
    state.settingsGroup = null;
    applySettingsMobileView('index');
  }
  function openSettings() {
    renderRules();
    loadDataDir();
    applyTheme();
    var amEl = $('autolockMinutes');
    if (amEl) amEl.value = (state.settings && state.settings.autolock_minutes) || 5;
    buildSettingsIndex();
    // 手机端默认显示各分组，点击分组才进入详细设置；桌面端仍平铺展示全部分组
    if (isNarrow()) showSettingsIndex();
    else applySettingsMobileView('', null);
    var closeBtn = $('closeSettings');
    if (closeBtn) closeBtn.textContent = '✕';
    var panel = $('settingsPanel');
    if (state.settingsCloseTimer) {
      clearTimeout(state.settingsCloseTimer);
      state.settingsCloseTimer = null;
    }
    panel.classList.remove('closing');
    panel.style.display = 'flex';
  }
  function closeSettings(instant) {
    var panel = $('settingsPanel');
    var wasOpen = mnavSettingsOpen;
    mnavSettingsOpen = false;
    var hide = function () {
      panel.style.display = 'none';
      panel.classList.remove('closing', 'mobile-index', 'mobile-detail');
      state.settingsCloseTimer = null;
      state.settingsGroup = null;
    };
    if (panel.style.display !== 'none' && isNarrow() && !instant) {
      // 手机端设置是一整页：先播放滑出动画再隐藏
      if (state.settingsCloseTimer) clearTimeout(state.settingsCloseTimer);
      panel.classList.add('closing');
      state.settingsCloseTimer = setTimeout(hide, 230);
    } else {
      hide();
    }
    if (wasOpen) {
      if (isNarrow()) {
        var back = state.settingsReturnTab || 'notes';
        if (back === 'settings' || back === 'dates') back = 'notes';
        applyMobileTab(back, { fromSettings: true });
      } else {
        positionNavIndicator();
      }
    }
  }
  function applyDataDir(showToast) {
    var p = ($('dirSelect').value || '').trim();
    return post('/api/data-dir', { path: p }).then(function (r) {
      if (!r || !r.ok) throw new Error((r && r.error) || '未知错误');
      if (state.settings) state.settings.share_dir = r.share || p;
      if (showToast !== false) toast(p ? '共享同步文件夹已更新' : '已关闭共享同步');
      loadDataDir();
      state.dates = [];
      // 同步/切换后重绘日期列表
      return loadDates().then(renderDates);
    });
  }
  function renderRules() {
    var wrap = $('rulesList');
    wrap.innerHTML = '';
    state.settings.rules.forEach(function (r, i) {
      var row = document.createElement('div');
      row.className = 'rule-row';
      row.innerHTML =
        '<input class="rname" type="text" value="' + escapeHtml(r.name) + '" placeholder="名称">' +
        '<input class="rtpl" type="text" value="' + escapeHtml(r.template) + '" placeholder="{n}.">' +
        '起始<input class="rstart" type="number" min="1" value="' + r.start + '">' +
        '<label class="sw"><input type="checkbox" ' + (r.enabled ? 'checked' : '') + '>启用</label>' +
        '<button class="rule-del" title="删除">×</button>';
      var inputs = row.querySelectorAll('input');
      inputs[0].addEventListener('input', function () { r.name = this.value; });
      inputs[1].addEventListener('input', function () { r.template = this.value; });
      inputs[2].addEventListener('input', function () { r.start = parseInt(this.value, 10) || 1; });
      inputs[3].addEventListener('change', function () { r.enabled = this.checked; });
      row.querySelector('.rule-del').addEventListener('click', function () {
        state.settings.rules.splice(i, 1); renderRules();
      });
      wrap.appendChild(row);
    });
  }

  function saveSettings() {
    var themeBtn = document.querySelector('#themeSeg button.active');
    state.settings.theme = themeBtn ? themeBtn.getAttribute('data-v') : 'light';
    var iconBtn = document.querySelector('#iconSeg button.active');
    state.settings.icon_style = iconBtn ? iconBtn.getAttribute('data-v') : 'auto';
    var stBtn = document.querySelector('#stickyStyleSeg button.active');
    state.settings.sticky_style = stBtn ? stBtn.getAttribute('data-v') : 'list';
    // 应用锁开关：之前保存时没读取「关闭/开启」分段按钮，导致点关闭后保存仍保持开启
    var lkBtn = document.querySelector('#lockSeg button.active');
    var lockOn = !!(lkBtn && lkBtn.getAttribute('data-v') === 'on');
    if (lockOn && state.settings.app_lock_hash) {
      state.settings.app_lock_enabled = true;
    } else {
      state.settings.app_lock_enabled = false;
      if (!lockOn) {
        // 关闭应用锁时一并清除 PIN，之后重新开启需重新设置
        state.settings.app_lock_salt = '';
        state.settings.app_lock_hash = '';
      }
    }
    var amEl = $('autolockMinutes');
    var am = parseInt(amEl ? amEl.value : '5', 10);
    if (isNaN(am)) am = 5;
    if (am < 1) am = 1;
    if (am > 1440) am = 1440;
    if (amEl) amEl.value = am;
    state.settings.autolock_minutes = am;
    state.settings.paper_color = $('paperColor').value;
    state.settings.default_font = $('defaultFont') ? $('defaultFont').value : '';
    // 数据目录也随「保存设置」一起提交：用户改了路径后习惯点底部的保存按钮，
    // 之前只保存主题/规则不提交目录，导致选了路径却不生效。
    var dirP = ($('dirSelect').value || '').trim();
    post('/api/settings', state.settings).then(function () {
      if (dirP !== (state.settings.share_dir || '')) {
        return applyDataDir(false);
      }
    }).then(function () {
      applyTheme();
      renderStickyList();
      closeSettings();
      toast('设置已保存');
    }).catch(function (e) {
      toast('保存失败：' + e.message);
    });
  }

  // ---------- 确认框 ----------
  function confirm(msg, cb) {
    $('confirmMsg').textContent = msg;
    state.confirmCb = cb;
    $('confirmPanel').style.display = 'flex';
  }

  // ---------- 侧栏折叠（竖屏/窄屏自动收缩）与拖宽 ----------
  var narrowQuery = window.matchMedia ? window.matchMedia('(max-width: 700px)') : null;
  var SIDEBAR_WIDTH_KEY = 'dn_sidebar_width';
  var SIDEBAR_DEFAULT_WIDTH = 210, SIDEBAR_MIN_WIDTH = 160, SIDEBAR_MAX_WIDTH = 460;
  var sidebarWidth = SIDEBAR_DEFAULT_WIDTH;
  var sidebarDrag = null;
  var skipSidebarHandleClick = false;
  function isNarrow() { return narrowQuery ? narrowQuery.matches : (window.innerWidth <= 700); }
  function maxSidebarWidth() {
    return Math.max(SIDEBAR_MIN_WIDTH, Math.min(SIDEBAR_MAX_WIDTH, window.innerWidth - 320));
  }
  function clampSidebarWidth(w) {
    var n = parseFloat(w);
    if (!isFinite(n) || n <= 0) n = SIDEBAR_DEFAULT_WIDTH;
    return Math.max(SIDEBAR_MIN_WIDTH, Math.min(maxSidebarWidth(), Math.round(n)));
  }
  function applySidebarWidth(w, persist) {
    sidebarWidth = clampSidebarWidth(w);
    document.documentElement.style.setProperty('--sidebar-w', sidebarWidth + 'px');
    if (persist) {
      try { localStorage.setItem(SIDEBAR_WIDTH_KEY, String(sidebarWidth)); } catch (e) { }
    }
  }
  function initSidebarWidth() {
    var saved = SIDEBAR_DEFAULT_WIDTH;
    try { saved = localStorage.getItem(SIDEBAR_WIDTH_KEY) || SIDEBAR_DEFAULT_WIDTH; } catch (e) { }
    applySidebarWidth(saved, false);
  }
  function updateSidebarHandle(collapsed) {
    var handle = $('sidebarHandle');
    if (!handle) return;
    handle.classList.toggle('collapsed', !!collapsed);
    handle.textContent = collapsed ? '›' : '‹';
    handle.title = collapsed ? '展开侧栏' : '拖动调整侧栏宽度，点击收起侧栏';
    handle.setAttribute('aria-label', collapsed ? '展开侧栏' : '收起侧栏（左右拖动可调整宽度）');
  }
  function setSidebarCollapsed(collapsed) {
    var sb = $('sidebar');
    var mask = $('sidebarMask');
    if (!sb) return;
    sb.classList.toggle('collapsed', !!collapsed);
    if (mask) mask.classList.toggle('show', isNarrow() && !collapsed);
    // 侧栏中间把手同步：收起态贴左沿、箭头 ›；展开态贴侧栏右沿、箭头 ‹
    updateSidebarHandle(collapsed);
  }
  function endSidebarDrag(e, cancel) {
    if (!sidebarDrag) return;
    var drag = sidebarDrag;
    sidebarDrag = null;
    document.body.classList.remove('sidebar-resizing');
    var el = drag.el;
    if (el) {
      try { if (el.hasPointerCapture && el.hasPointerCapture(drag.id)) el.releasePointerCapture(drag.id); } catch (err) { }
    }
    if (drag.moved && !cancel) {
      applySidebarWidth(sidebarWidth, true);
      skipSidebarHandleClick = true;
      setTimeout(function () { skipSidebarHandleClick = false; }, 80);
    }
  }
  function bindSidebarDrag(el) {
    if (!el) return;
    el.addEventListener('pointerdown', function (e) {
      if (isNarrow()) return;
      if (e.button !== undefined && e.button !== 0 && e.pointerType === 'mouse') return;
      var sb = $('sidebar');
      if (!sb || sb.classList.contains('collapsed')) return;
      sidebarDrag = { id: e.pointerId, el: el, startX: e.clientX, startW: sidebarWidth, moved: false };
      // 立即捕获指针，保证鼠标移出窄边界后仍能持续拖动；未移动时把手仍正常触发 click
      try { el.setPointerCapture(e.pointerId); } catch (err) { }
    });
    el.addEventListener('pointermove', function (e) {
      if (!sidebarDrag || e.pointerId !== sidebarDrag.id) return;
      var dx = e.clientX - sidebarDrag.startX;
      if (!sidebarDrag.moved && Math.abs(dx) < 4) return;
      if (!sidebarDrag.moved) {
        sidebarDrag.moved = true;
        document.body.classList.add('sidebar-resizing');
      }
      applySidebarWidth(sidebarDrag.startW + dx, false);
      if (e.cancelable) e.preventDefault();
    });
    el.addEventListener('pointerup', function (e) { if (sidebarDrag && e.pointerId === sidebarDrag.id) endSidebarDrag(e, false); });
    el.addEventListener('pointercancel', function (e) { if (sidebarDrag && e.pointerId === sidebarDrag.id) endSidebarDrag(e, true); });
    el.addEventListener('lostpointercapture', function (e) { if (sidebarDrag && e.pointerId === sidebarDrag.id) endSidebarDrag(e, false); });
  }
  function initSidebar() {
    var mask = $('sidebarMask');
    initSidebarWidth();
    initSidebarSectionOrder();
    // 初始：窄屏收起，宽屏展开
    setSidebarCollapsed(isNarrow());
    var handle = $('sidebarHandle');
    if (handle) {
      handle.addEventListener('click', function () {
        if (skipSidebarHandleClick) { skipSidebarHandleClick = false; return; }
        var sb = $('sidebar');
        setSidebarCollapsed(!sb.classList.contains('collapsed'));
      });
      // 把手与侧栏右沿整条热区都支持拖动调整宽度（窄屏与收起态不参与）
      bindSidebarDrag(handle);
    }
    bindSidebarDrag($('sidebarResizer'));
    if (mask) mask.addEventListener('click', function () { setSidebarCollapsed(true); });
    // 窗口尺寸变化：宽窄切换时同步默认状态；宽屏下把侧栏宽度限制在当前窗口允许范围内
    var onResize = function () {
      setSidebarCollapsed(isNarrow());
      if (!isNarrow()) {
        var clamped = clampSidebarWidth(sidebarWidth);
        if (clamped !== sidebarWidth) applySidebarWidth(clamped, true);
      }
      renderStickyList();
      if (isNarrow()) {
        if (document.body.classList.contains('todo-open')) state.mtab = 'todos';
        if (!document.body.getAttribute('data-mtab')) document.body.setAttribute('data-mtab', state.mtab || 'notes');
        else document.body.setAttribute('data-mtab', state.mtab || 'notes');
        setTimeout(function () { positionNavIndicator(); }, 80);
      } else {
        document.body.removeAttribute('data-mtab');
        if (isTodoOpen()) state.mtab = 'notes';
      }
    };
    if (narrowQuery && narrowQuery.addEventListener) narrowQuery.addEventListener('change', onResize);
    else if (narrowQuery && narrowQuery.addListener) narrowQuery.addListener(onResize);
    else window.addEventListener('resize', onResize);
    // 桌面端拖动窗口边缘时持续收敛宽度，避免遗留过宽侧栏挤压编辑区
    window.addEventListener('resize', function () {
      if (isNarrow() || sidebarDrag) return;
      var clamped = clampSidebarWidth(sidebarWidth);
      if (clamped !== sidebarWidth) applySidebarWidth(clamped, false);
    });
  }

  // ---------- 侧栏分区（速记笔记 / 便签笔记 / 待办事项）拖动换位置 ----------
  var SIDEBAR_ORDER_KEY = 'dn_sidebar_section_order';
  var SIDEBAR_SECTION_KEYS = ['date', 'sticky', 'todo'];
  var sidebarSectionDrag = null;
  function getSidebarSections() {
    return Array.prototype.slice.call(document.querySelectorAll('#sidebar .side-section'));
  }
  function normalizeSidebarSectionOrder(order) {
    if (!order || !order.length) return SIDEBAR_SECTION_KEYS.slice();
    var out = [];
    SIDEBAR_SECTION_KEYS.forEach(function (k) { if (order.indexOf(k) >= 0) out.push(k); });
    SIDEBAR_SECTION_KEYS.forEach(function (k) { if (out.indexOf(k) < 0) out.push(k); });
    return out;
  }
  function applySidebarSectionOrder(order) {
    var container = $('sideSections');
    if (!container) return;
    var map = {};
    getSidebarSections().forEach(function (sec) { map[sec.getAttribute('data-section')] = sec; });
    var normalized = normalizeSidebarSectionOrder(order);
    // 依次 appendChild 到容器末尾：每个分区按目标顺序排到末尾，最终顺序即为 normalized
    normalized.forEach(function (key) {
      var sec = map[key];
      if (sec) container.appendChild(sec);
    });
  }
  function saveSidebarSectionOrder() {
    var order = getSidebarSections().map(function (sec) { return sec.getAttribute('data-section'); });
    try { localStorage.setItem(SIDEBAR_ORDER_KEY, JSON.stringify(order)); } catch (e) { }
  }
  function getSectionInlineOffsetY(sec) {
    var m = /translateY\((-?[\d.]+)px\)/.exec((sec && sec.style && sec.style.transform) || '');
    return m ? parseFloat(m[1]) : 0;
  }
  function cancelSectionAnimations(sec) {
    if (!sec || !sec.getAnimations) return;
    sec.getAnimations().forEach(function (a) {
      if (a.effect && a.effect.target === sec) { try { a.cancel(); } catch (e) { } }
    });
  }
  // 分区在弹性容器里的布局槽位顶部（忽略位移 / 动画变换）
  function sidebarSectionSlotTop(sec) {
    var container = $('sideSections');
    if (!container) return sec.getBoundingClientRect().top;
    var y = 0;
    for (var i = 0; i < container.children.length; i++) {
      var child = container.children[i];
      if (child === sec) break;
      y += child.offsetHeight;
    }
    return container.getBoundingClientRect().top + y;
  }
  function sidebarSectionSpan(sec) {
    var top = sidebarSectionSlotTop(sec);
    var h = sec.offsetHeight || sec.getBoundingClientRect().height;
    return { top: top, bottom: top + h };
  }
  // 拖动换位动画：
  // - 被拖动分区保持跟手（translateY 跟随指针并置于最上层）；
  // - 其他分区用 FLIP 从旧位置平滑滑到新位置，形成让位动画；
  // - 松手后被拖动分区从当前指针位置平滑回落到最终槽位。
  function moveSidebarSectionWithAnimation(dragSection, ref, desiredTopViewport) {
    var container = $('sideSections');
    if (!container) return;
    var sections = getSidebarSections();
    if (ref === dragSection) return;
    var currentIndex = sections.indexOf(dragSection);
    var refIndex = ref ? sections.indexOf(ref) : sections.length;
    if (currentIndex < 0 || refIndex < 0) return;
    // 目标插入位置与当前位置一致时不需要换序
    if ((ref === dragSection.nextElementSibling) || (!ref && currentIndex === sections.length - 1)) return;
    var oldTops = {};
    sections.forEach(function (sec) {
      oldTops[sec.getAttribute('data-section')] = sec.getBoundingClientRect().top;
    });
    // 非拖动分区：取消上一次未完成的让位动画并回到布局基准位置
    sections.forEach(function (sec) {
      if (sec === dragSection) return;
      cancelSectionAnimations(sec);
      sec.style.transform = '';
    });
    container.insertBefore(dragSection, ref || null);
    // 其余分区：从换位前的视觉位置平滑滑到新槽位
    getSidebarSections().forEach(function (sec) {
      if (sec === dragSection) return;
      var key = sec.getAttribute('data-section');
      var oldTop = oldTops[key];
      if (typeof oldTop !== 'number') return;
      var newTop = sec.getBoundingClientRect().top;
      var delta = oldTop - newTop;
      if (Math.abs(delta) > 0.5 && sec.animate) {
        cancelSectionAnimations(sec);
        sec.style.transform = '';
        sec.animate([
          { transform: 'translateY(' + delta + 'px)' },
          { transform: 'translateY(0px)' }
        ], { duration: 210, easing: 'cubic-bezier(.22,1,.36,1)' });
      }
    });
    // 被拖动分区：换位后重新按目标视觉位置补偿到新槽位，保持跟手
    if (typeof desiredTopViewport === 'number') {
      dragSection.style.transform = 'none';
      var newBaseTop = dragSection.getBoundingClientRect().top;
      dragSection.style.transform = 'translateY(' + (desiredTopViewport - newBaseTop) + 'px)';
    }
  }
  function endSidebarSectionDrag(e, cancel) {
    if (!sidebarSectionDrag) return;
    var drag = sidebarSectionDrag;
    sidebarSectionDrag = null;
    var sec = drag.section;
    document.body.classList.remove('sidebar-section-dragging');
    try { if (drag.el.hasPointerCapture && drag.el.hasPointerCapture(drag.id)) drag.el.releasePointerCapture(drag.id); } catch (err) { }
    if (sec) {
      clearTimeout(sec._dragSettleTimer);
      if (drag.moved) {
        // 松手后从指针位置平滑回落到最终槽位，再清除拖动样式
        cancelSectionAnimations(sec);
        var curOffset = getSectionInlineOffsetY(sec);
        sec.style.transform = '';
        if (Math.abs(curOffset) > 0.5 && sec.animate) {
          var settle = sec.animate([
            { transform: 'translateY(' + curOffset + 'px)' },
            { transform: 'translateY(0px)' }
          ], { duration: 240, easing: 'cubic-bezier(.22,1,.36,1)' });
          var finish = function () { sec.classList.remove('dragging'); sec.style.transform = ''; };
          settle.onfinish = finish;
          sec._dragSettleTimer = setTimeout(finish, 320);
        } else {
          sec.classList.remove('dragging');
        }
      } else {
        sec.classList.remove('dragging');
      }
    }
    if (drag.moved && !cancel) {
      saveSidebarSectionOrder();
      // 分区位置变化后重新计算各列表限高（无影响时为空操作，保持与其他布局逻辑一致）
      if (typeof renderStickyList === 'function') renderStickyList();
    }
  }
  function bindSidebarSectionDrag(sec) {
    var head = sec.querySelector('.side-head');
    if (!head) return;
    head.addEventListener('pointerdown', function (e) {
      if (isNarrow()) return;
      if (e.button !== undefined && e.button !== 0 && e.pointerType === 'mouse') return;
      var t = e.target;
      if (t && t.closest && t.closest('button')) return;
      // 触屏只允许从左侧拖动手柄发起，避免影响侧栏滚动
      if (e.pointerType && e.pointerType !== 'mouse' && !(t && t.closest && t.closest('.side-grip'))) return;
      sidebarSectionDrag = { id: e.pointerId, el: head, section: sec, startY: e.clientY, startX: e.clientX, moved: false };
      try { head.setPointerCapture(e.pointerId); } catch (err) { }
      if (e.pointerType === 'mouse' && e.cancelable) e.preventDefault();
    });
    head.addEventListener('pointermove', function (e) {
      if (!sidebarSectionDrag || e.pointerId !== sidebarSectionDrag.id) return;
      var drag = sidebarSectionDrag;
      var sec = drag.section;
      var dy = e.clientY - drag.startY, dx = e.clientX - drag.startX;
      if (!drag.moved && Math.abs(dy) < 5 && Math.abs(dx) < 5) return;
      if (!drag.moved) {
        drag.moved = true;
        clearTimeout(sec._dragSettleTimer);
        // 若折叠过渡还没结束，先收尾避免行内高度与拖动冲突
        if (typeof applySectionCollapsedAnimated._finish === 'function') {
          var pendingFoldFinish = applySectionCollapsedAnimated._finish;
          applySectionCollapsedAnimated._finish = null;
          pendingFoldFinish();
        }
        // 若上一次回落动画尚未结束，先记录当前视觉位置再接管，避免跳动
        var visualTop = sec.getBoundingClientRect().top;
        cancelSectionAnimations(sec);
        sec.style.transform = 'none';
        var baseTop = sec.getBoundingClientRect().top;
        drag.grabOffset = drag.startY - visualTop;
        drag.height = sec.offsetHeight || sec.getBoundingClientRect().height;
        sec.style.transform = 'translateY(' + (visualTop - baseTop) + 'px)';
        sec.classList.add('dragging');
        document.body.classList.add('sidebar-section-dragging');
      }
      var container = $('sideSections');
      if (!container) return;
      var cRect = container.getBoundingClientRect();
      var maxTop = Math.max(cRect.top, cRect.bottom - drag.height);
      var desiredTop = Math.max(cRect.top, Math.min(maxTop, e.clientY - drag.grabOffset));
      // 被拖动分区跟手：直接按指针位置设置位移
      sec.style.transform = 'none';
      var currentBaseTop = sec.getBoundingClientRect().top;
      sec.style.transform = 'translateY(' + (desiredTop - currentBaseTop) + 'px)';
      // 以被拖动分区中心判断应插入到哪个位置
      var center = desiredTop + drag.height / 2;
      var sections = getSidebarSections();
      var target = null;
      for (var i = 0; i < sections.length; i++) {
        var other = sections[i];
        if (other === sec) continue;
        var span = sidebarSectionSpan(other);
        if (center < (span.top + span.bottom) / 2) { target = other; break; }
      }
      moveSidebarSectionWithAnimation(sec, target || null, desiredTop);
      if (e.cancelable) e.preventDefault();
    });
    head.addEventListener('pointerup', function (e) { if (sidebarSectionDrag && e.pointerId === sidebarSectionDrag.id) endSidebarSectionDrag(e, false); });
    head.addEventListener('pointercancel', function (e) { if (sidebarSectionDrag && e.pointerId === sidebarSectionDrag.id) endSidebarSectionDrag(e, true); });
    head.addEventListener('lostpointercapture', function (e) { if (sidebarSectionDrag && e.pointerId === sidebarSectionDrag.id) endSidebarSectionDrag(e, false); });
  }
  function initSidebarSectionOrder() {
    var saved = null;
    try { saved = JSON.parse(localStorage.getItem(SIDEBAR_ORDER_KEY) || 'null'); } catch (e) { }
    applySidebarSectionOrder(normalizeSidebarSectionOrder(saved));
    getSidebarSections().forEach(bindSidebarSectionDrag);
  }

  // ---------- 手机端底部悬浮玻璃导航 ----------
  var mnavSettingsOpen = false;
  var lastNavKey = null;
  // 触觉反馈：部分手机浏览器 / WebView 支持 navigator.vibrate，不支持时静默忽略
  function haptic(ms) {
    try { if (navigator.vibrate) navigator.vibrate(ms || 8); } catch (e) { }
  }
  function navKeyFor(tab) { return tab === 'sticky-edit' ? 'stickies' : tab; }
  function positionNavIndicator(activeKey) {
    var nav = $('mobileNav');
    var ind = $('mnavIndicator');
    if (!nav || !ind) return;
    var key = activeKey || (mnavSettingsOpen ? 'settings' : (state.mtab || 'notes'));
    key = navKeyFor(key);
    var item = nav.querySelector('.mnav-item[data-mtab="' + key + '"]');
    if (!item || !item.offsetWidth) return;
    nav.querySelectorAll('.mnav-item').forEach(function (b) {
      b.classList.toggle('active', b === item);
    });
    ind.style.width = item.offsetWidth + 'px';
    ind.style.transform = 'translate3d(' + item.offsetLeft + 'px,0,0)';
    // 切换分类时镜片指示器做一次「液态回弹」放大高光
    if (lastNavKey && lastNavKey !== key) {
      ind.classList.remove('lens-pop');
      void ind.offsetWidth;
      ind.classList.add('lens-pop');
      clearTimeout(ind._popTimer);
      ind._popTimer = setTimeout(function () { ind.classList.remove('lens-pop'); }, 560);
    }
    lastNavKey = key;
  }
  // 统一的手机端页面切换；注意 'sticky-edit' 表示正在编辑某条便签，导航仍高亮「便签」
  function applyMobileTab(tab, opts) {
    opts = opts || {};
    if (tab !== 'notes' && tab !== 'stickies' && tab !== 'sticky-edit' && tab !== 'dates' && tab !== 'todos') tab = 'notes';
    if (tab === 'stickies') {
      if (state.mtab === 'sticky-edit') {
        // 正在编辑便签时再点底部「便签」→ 回到便签列表
        state.stickyView = 'list';
      } else if (state.stickyView === 'edit' && state.rememberedStickyId) {
        var hit = null;
        state.stickies.forEach(function (x) { if (x.id === state.rememberedStickyId) hit = x; });
        if (hit) {
          // 从其它页面返回便签：自动回到上次选中的便签，不用重新选择
          openSticky(hit.id);
          return;
        }
      }
    }
    if (tab === 'sticky-edit' && !state.currentStickyId) {
      if (state.rememberedStickyId && state.stickyView === 'edit') {
        var hit2 = null;
        state.stickies.forEach(function (x) { if (x.id === state.rememberedStickyId) hit2 = x; });
        if (hit2) { openSticky(hit2.id); return; }
      }
      tab = 'stickies';
    }
    // 从便签编辑回到「速记」：恢复按日期显示当前笔记，不能继续显示便签内容
    if (tab === 'notes' && state.currentStickyId && !opts.keepSticky) {
      switchDate(state.current || todayStr());
    }
    // 手机端切到其它页面（速记 / 便签列表 / 待办 / 其它）也视为离开当前速记/便签
    if (isNarrow() && tab !== 'sticky-edit' && state.mtab !== tab) markCurrentLeft();
    state.mtab = tab;
    document.body.setAttribute('data-mtab', tab);
    if (tab !== 'todos') {
      closeTodoMode();
      renderTodoSidebar();
      renderDates();
      renderStickyList();
    } else {
      if (state.dirty) saveNow();
      flushTodoSave();
      document.body.classList.add('todo-open');
      renderDates();
      renderStickyList();
      if (!state.currentTodoId || !todoFind(state.currentTodoId)) {
        if (state.todos.length) state.currentTodoId = state.todos[0].id;
        else ensureTodoPage(true);
      }
      renderTodoAll();
    }
    if (tab !== 'notes') hideContextMenu();
    if (tab === 'stickies') { state.stickyView = 'list'; renderStickyList(); }
    positionNavIndicator(tab);
  }
  function setMobileTab(tab) {
    // 若设置页正开着，点底部其它导航时直接把设置页收起
    if (mnavSettingsOpen) {
      mnavSettingsOpen = false;
      var panel = $('settingsPanel');
      if (state.settingsCloseTimer) { clearTimeout(state.settingsCloseTimer); state.settingsCloseTimer = null; }
      if (panel) { panel.classList.remove('closing'); panel.style.display = 'none'; }
    }
    applyMobileTab(tab);
  }
  // 速记列表（日期筛选 / 搜索）不是独立分类，从速记页进入、选完自动回到速记页
  function openDatesSheet() {
    hideContextMenu();
    document.body.setAttribute('data-mtab', 'dates');
    renderDates();
    positionNavIndicator(state.mtab || 'notes');
  }
  function openSettingsFromNav() {
    if (isNarrow()) {
      if (!mnavSettingsOpen) {
        var cur = state.mtab || 'notes';
        if (cur === 'dates') cur = 'notes';
        state.settingsReturnTab = cur;
      }
      mnavSettingsOpen = true;
      // 手机端设置是独立整页（不是弹窗），用 data-mtab="settings" 驱动页面切换
      document.body.setAttribute('data-mtab', 'settings');
    } else {
      mnavSettingsOpen = true;
    }
    positionNavIndicator('settings');
    openSettings();
  }
  function activateMobileNavItem(btn) {
    if (!btn) return;
    var tab = btn.getAttribute('data-mtab');
    haptic(10);
    if (tab === 'settings') { openSettingsFromNav(); return; }
    setMobileTab(tab);
  }
  function initMobileNav() {
    var nav = $('mobileNav');
    if (!nav) return;
    document.body.setAttribute('data-mtab', state.mtab || 'notes');
    nav.querySelectorAll('.mnav-item').forEach(function (btn) {
      btn.addEventListener('click', function () {
        if (nav._suppressClick) return;
        activateMobileNavItem(btn);
      });
    });
    // ===== FlClash / prism_ui NavigationDock 风格跟手交互 =====
    // 按住 Dock 抬升镜片，横向拖动时镜片吸附最近 tab 并随速度轻微拉伸（jelly），松手选中并回弹。
    var navPress = null;
    function endNavPress(e, cancelled) {
      if (!navPress || (e && e.pointerId !== navPress.id)) return;
      var p = navPress;
      navPress = null;
      nav.classList.remove('pressing');
      p.ind.classList.remove('dragging');
      p.items.forEach(function (it) { it.classList.remove('lens-near'); });
      try { if (e && nav.hasPointerCapture && nav.hasPointerCapture(e.pointerId)) nav.releasePointerCapture(e.pointerId); } catch (err) { }
      if (cancelled || !p.moved) { if (cancelled) positionNavIndicator(); return; }
      if (p.target) {
        nav._suppressClick = true;
        setTimeout(function () { nav._suppressClick = false; }, 90);
        activateMobileNavItem(p.target);
      } else {
        positionNavIndicator();
      }
    }
    nav.addEventListener('pointerdown', function (e) {
      if (e.pointerType === 'mouse' && e.button !== 0) return;
      var ind = $('mnavIndicator');
      if (!ind) return;
      var items = Array.prototype.slice.call(nav.querySelectorAll('.mnav-item'));
      if (!items.length) return;
      navPress = {
        id: e.pointerId, startX: e.clientX, startY: e.clientY, lastX: e.clientX,
        lastT: (window.performance && performance.now) ? performance.now() : Date.now(),
        moved: false, target: null, items: items, ind: ind
      };
      nav.classList.add('pressing');
      ind.classList.add('dragging');
      // 注意：不能在这里立刻 setPointerCapture。捕获后 click 会落到 nav 而不是具体 tab 按钮，
      // 导致轻点底部导航（设置等）完全不触发 click。等确实拖动超过阈值后再捕获。
    });
    nav.addEventListener('pointermove', function (e) {
      if (!navPress || e.pointerId !== navPress.id) return;
      var dx = e.clientX - navPress.startX, dy = e.clientY - navPress.startY;
      if (!navPress.moved && Math.abs(dx) < 6) return;
      if (!navPress.moved && Math.abs(dy) > 18 && Math.abs(dy) > Math.abs(dx)) return;
      if (!navPress.moved) {
        try { nav.setPointerCapture(e.pointerId); } catch (err) { }
      }
      navPress.moved = true;
      var now = (window.performance && performance.now) ? performance.now() : Date.now();
      var dt = Math.max(8, now - navPress.lastT);
      var vx = (e.clientX - navPress.lastX) / dt; // px/ms
      navPress.lastX = e.clientX; navPress.lastT = now;
      var rect = nav.getBoundingClientRect();
      var x = e.clientX - rect.left;
      var best = null, bestD = 1e9;
      navPress.items.forEach(function (it) {
        var r = it.getBoundingClientRect();
        var center = r.left + r.width / 2 - rect.left;
        var d = Math.abs(x - center);
        if (d < bestD) { bestD = d; best = it; }
      });
      if (!best) return;
      navPress.target = best;
      navPress.items.forEach(function (it) { it.classList.toggle('lens-near', it === best); });
      var speed = Math.max(-1, Math.min(1, vx * 0.85));
      var stretch = 1 + speed * 0.10;
      var w = Math.max(36, best.offsetWidth * stretch);
      var left = best.offsetLeft - (w - best.offsetWidth) / 2;
      navPress.ind.style.width = w + 'px';
      navPress.ind.style.transform = 'translate3d(' + left + 'px,0,0)';
    });
    nav.addEventListener('pointerup', function (e) { endNavPress(e, false); });
    nav.addEventListener('pointercancel', function (e) { endNavPress(e, true); });
    var openDates = $('openDatesBtn');
    if (openDates) openDates.addEventListener('click', function () { haptic(8); openDatesSheet(); });
    var backStickies = $('backStickiesBtn');
    if (backStickies) backStickies.addEventListener('click', function () { haptic(8); state.stickyView = 'list'; setMobileTab('stickies'); });
    var backDates = $('datesBackBtn');
    if (backDates) backDates.addEventListener('click', function () { haptic(8); setMobileTab('notes'); });
    positionNavIndicator(state.mtab || 'notes');
    // 手机端软键盘适配：
    // Android WebView 弹键盘会压缩布局视口，页面高度直接用 100% 跟随可视区域，不再用 JS 锁定 --app-h，
    // 避免页面高于可视区导致内容被裁剪、底部导航悬在键盘上方；编辑聚焦时给 body 加 kb-open，
    // 隐藏底部导航并暂停高成本装饰动画，腾出编辑空间并明显降低安卓呼出键盘的卡顿。
    (function () {
      var isEditableEl = function (el) {
        if (!el) return false;
        var tag = (el.tagName || '').toLowerCase();
        return tag === 'input' || tag === 'textarea' || tag === 'select' || el.isContentEditable;
      };
      var isEditorEl = function (el) {
        return !!(el && el.closest && el.closest('#editor'));
      };
      document.documentElement.style.removeProperty('--app-h');
      var setKbOpen = function (on) {
        if (document.body.classList.contains('kb-open') === !!on) return;
        document.body.classList.toggle('kb-open', !!on);
        if (!on) document.body.classList.remove('kb-typing');
      };
      var baseH = window.innerHeight || 0;
      var lastW = window.innerWidth || 0;
      var raf = 0;
      var hadKbVisible = false;
      var keyboardVisible = function () {
        var ih = window.innerHeight || 0;
        var vh = window.visualViewport ? window.visualViewport.height : ih;
        return ih < baseH - 80 || vh < baseH - 80;
      };
      var syncKbState = function () {
        if (!isNarrow()) { setKbOpen(false); return; }
        var ae = document.activeElement;
        var editing = isEditableEl(ae);
        var kbVis = keyboardVisible();
        if (kbVis) {
          hadKbVisible = true;
          setKbOpen(true);
          if (isEditorEl(ae)) document.body.classList.add('kb-typing');
          return;
        }
        if (hadKbVisible) {
          // 键盘由可见变为收起（例如安卓返回键收起键盘），即使输入框仍聚焦也恢复完整界面
          hadKbVisible = false;
          setKbOpen(false);
          return;
        }
        if (editing) {
          // 刚聚焦、键盘尚未弹出完成：立即进入对应状态，让键盘动画期间少做重绘
          setKbOpen(true);
          if (isEditorEl(ae)) document.body.classList.add('kb-typing');
        } else {
          setKbOpen(false);
        }
      };
      document.addEventListener('focusin', function (e) {
        if (!isEditableEl(e.target) || !isNarrow()) return;
        setKbOpen(true);
        if (isEditorEl(e.target)) document.body.classList.add('kb-typing');
        setTimeout(syncKbState, 320);
      }, true);
      document.addEventListener('focusout', function () {
        // 部分安卓 WebView 失焦后 activeElement 尚未更新，延后一点再判断
        setTimeout(syncKbState, 120);
      }, true);
      var onViewportChange = function () {
        if (raf) return;
        raf = window.requestAnimationFrame(function () {
          raf = 0;
          var w = window.innerWidth || 0;
          if (w !== lastW) {
            lastW = w;
            if (isNarrow()) positionNavIndicator();
          }
          var ih = window.innerHeight || 0;
          if (ih > baseH) baseH = ih;
          var ae = document.activeElement;
          var kbVis = keyboardVisible();
          if (kbVis) {
            hadKbVisible = true;
            setKbOpen(true);
            if (isEditorEl(ae)) document.body.classList.add('kb-typing');
          } else if (hadKbVisible) {
            hadKbVisible = false;
            setKbOpen(false);
          } else if (!isEditableEl(ae)) {
            setKbOpen(false);
          }
        });
      };
      window.addEventListener('resize', onViewportChange);
      if (window.visualViewport) window.visualViewport.addEventListener('resize', onViewportChange);
      window.addEventListener('orientationchange', function () {
        setTimeout(function () {
          var ih = window.innerHeight || 0;
          var vh = window.visualViewport ? window.visualViewport.height : 0;
          baseH = Math.max(ih, vh);
          hadKbVisible = false;
          syncKbState();
          if (isNarrow()) positionNavIndicator();
        }, 350);
      });
      syncKbState();
    })();
  }

  // ---------- 速记笔记 / 便签分组折叠（带动画） ----------
  function setSectionCollapsed(kind, collapsed) {
    var wrap = $(kind + 'Wrap');
    var btn = $(kind + 'ToggleBtn');
    if (!wrap) return;
    wrap.classList.toggle('collapsed', !!collapsed);
    // 同步分区容器状态：宽屏下收起的分区只保留分组标题，其余展开分区平分高度
    var sec = wrap.closest ? wrap.closest('.side-section') : null;
    if (sec) sec.classList.toggle('collapsed', !!collapsed);
    if (btn) {
      btn.textContent = collapsed ? '▸' : '▾';
      var kindLabel = kind === 'date' ? '速记笔记' : (kind === 'sticky' ? '便签笔记' : '待办事项');
      btn.title = (collapsed ? '展开' : '收起') + kindLabel;
    }
  }
  // 宽屏下展开 / 收起分区的行高过渡动画：三个分区从当前实际高度平滑过渡到新的均分高度
  function applySectionCollapsedAnimated(kind, collapsed) {
    var container = $('sideSections');
    var sections = container ? getSidebarSections() : [];
    if (!container || isNarrow() || sections.length < 3 || !sections[0].animate) {
      setSectionCollapsed(kind, collapsed);
      return;
    }
    // 新生效前先把上一次未完成的过渡收尾
    if (typeof applySectionCollapsedAnimated._finish === 'function') {
      var prevFinish = applySectionCollapsedAnimated._finish;
      applySectionCollapsedAnimated._finish = null;
      prevFinish();
    }
    var version = (applySectionCollapsedAnimated.version || 0) + 1;
    applySectionCollapsedAnimated.version = version;
    var wraps = sections.map(function (sec) { return sec.querySelector('.fold-wrap'); }).filter(Boolean);
    sections.forEach(function (sec) {
      cancelSectionAnimations(sec);
      sec.style.transition = 'none';
      sec.style.transform = '';
      sec.style.flex = '';
      sec.style.height = '';
      sec.style.overflow = '';
    });
    wraps.forEach(function (w) { w.style.transition = 'none'; });
    void container.offsetHeight;
    var fromH = sections.map(function (sec) { return sec.getBoundingClientRect().height; });
    // 先应用目标状态并测出各分区最终高度
    setSectionCollapsed(kind, collapsed);
    void container.offsetHeight;
    var toH = sections.map(function (sec) { return sec.getBoundingClientRect().height; });
    var wrap = $(kind + 'Wrap');
    var targetSec = wrap && wrap.closest ? wrap.closest('.side-section') : null;
    if (collapsed && wrap) {
      // 收起过程中先保持内容可见并随行高被裁切，动画结束后再隐藏内容
      wrap.classList.remove('collapsed');
      if (targetSec) targetSec.classList.remove('collapsed');
    }
    sections.forEach(function (sec, i) {
      sec.style.flex = '0 0 auto';
      sec.style.height = fromH[i] + 'px';
      sec.style.overflow = 'hidden';
    });
    void container.offsetHeight;
    var anims = [];
    sections.forEach(function (sec, i) {
      if (Math.abs(fromH[i] - toH[i]) < 0.5) return;
      // fill: 'forwards' 让动画结束后停在目标高度，直到收尾清行内样式，避免中途回弹闪一下
      var a = sec.animate([
        { height: fromH[i] + 'px' },
        { height: toH[i] + 'px' }
      ], { duration: 260, easing: 'cubic-bezier(.22,1,.36,1)', fill: 'forwards' });
      anims.push(a);
    });
    var finish = function () {
      if (applySectionCollapsedAnimated._finish === finish) applySectionCollapsedAnimated._finish = null;
      if (version === applySectionCollapsedAnimated.version) {
        var w = $(kind + 'Wrap');
        var s = w && w.closest ? w.closest('.side-section') : null;
        if (w) w.classList.toggle('collapsed', !!collapsed);
        if (s) s.classList.toggle('collapsed', !!collapsed);
      }
      // 先应用最终样式，再取消 forwards 动画并清行内高度，全部在同一帧内完成，避免闪屏
      anims.forEach(function (a) { try { a.cancel(); } catch (e) { } });
      sections.forEach(function (sec) {
        sec.style.transition = '';
        sec.style.flex = '';
        sec.style.height = '';
        sec.style.overflow = '';
      });
      wraps.forEach(function (w) { w.style.transition = ''; });
    };
    applySectionCollapsedAnimated._finish = finish;
    clearTimeout(applySectionCollapsedAnimated._timer);
    applySectionCollapsedAnimated._timer = setTimeout(finish, 265);
  }
  function initFolds() {
    $('dateToggleBtn').addEventListener('click', function () {
      applySectionCollapsedAnimated('date', !$('dateWrap').classList.contains('collapsed'));
    });
    $('stickyToggleBtn').addEventListener('click', function () {
      applySectionCollapsedAnimated('sticky', !$('stickyWrap').classList.contains('collapsed'));
    });
    if ($('todoToggleBtn')) $('todoToggleBtn').addEventListener('click', function () {
      applySectionCollapsedAnimated('todo', !$('todoWrap').classList.contains('collapsed'));
    });
  }

  // ---------- 斜杠快捷菜单（/ 插入标题、列表、分割线、表格） ----------
  var lastEnterMods = null;
  // 记录回车前的光标所在块与时间，用于 keydown / beforeinput 被吞后由 input 事件兜底续圆点
  var enterPendingTs = 0;
  var enterPrevBlock = null;
  // 无序列表圆点前缀：圆点后跟不换行空格（&nbsp;），浏览器继续输入时不会把尾随空格折叠掉。
  var BULLET_PREFIX = '·\u00a0';
  // 返回行首无序列表前缀长度（0 表示不是圆点行）：兼容「· 」「·\u00a0」「·」以及
  // 其它中点/圆点字符（• ・ ∙），避免输入法或旧笔记里的圆点识别不到。
  function bulletPrefixLen(text) {
    if (!text) return 0;
    var c0 = text.charAt(0);
    if ('·•・∙'.indexOf(c0) < 0) return 0;
    var c1 = text.charAt(1);
    return (c1 === ' ' || c1 === '\u00a0' || c1 === '\u3000') ? 2 : 1;
  }
  function currentTopBlock() {
    var ed = $('editor');
    var sel = window.getSelection();
    if (!ed || !sel || !sel.rangeCount) return null;
    var r = sel.getRangeAt(0);
    if (!ed.contains(r.startContainer)) return null;
    var b = r.startContainer;
    while (b && b.parentNode !== ed) b = b.parentNode;
    return b || null;
  }
  function markEnterPending() {
    enterPendingTs = Date.now();
    enterPrevBlock = currentTopBlock();
  }
  // 兜底：某些 WebView/软键盘回车时 keydown/beforeinput 都没走到 handleEnter，
  // 浏览器已默认插入新行；此时若上一行是非空圆点行且新行没有圆点，自动补上「· 」前缀。
  function tryBulletContinuationAfterEnter(e) {
    var isLine = !!(e && (e.inputType === 'insertParagraph' || e.inputType === 'insertLineBreak'));
    var recent = enterPendingTs && (Date.now() - enterPendingTs < 1200);
    var unknownType = !e || !e.inputType;
    if (!isLine && !recent && !unknownType) return false;
    enterPendingTs = 0;
    var editor = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return false;
    var range = sel.getRangeAt(0);
    if (!editor.contains(range.startContainer)) return false;
    var block = range.startContainer;
    while (block && block.parentNode !== editor) block = block.parentNode;
    if (!block) return false;
    // 没有 inputType 的老 WebView：只在光标位于新建的空行时才兜底，避免普通输入误加圆点
    if (!isLine && !recent && (blockPlainText(block) || '').trim()) return false;
    if (block.nodeType === 1 && (block.tagName === 'TABLE' || block.tagName === 'HR' || /^H[1-4]$/i.test(block.tagName))) return false;
    if (bulletPrefixLen(blockPlainText(block)) > 0) return false;
    function isNonEmptyBullet(node) {
      if (!node) return false;
      if (node.nodeType === 1 && (node.tagName === 'TABLE' || node.tagName === 'HR')) return false;
      if (node.nodeType !== 1 && node.nodeType !== 3) return false;
      var t = blockPlainText(node);
      var l = bulletPrefixLen(t);
      return l > 0 && !!t.substring(l).trim();
    }
    var prev = null;
    if (enterPrevBlock && enterPrevBlock !== block && editor.contains(enterPrevBlock) && isNonEmptyBullet(enterPrevBlock)) {
      prev = enterPrevBlock;
    } else {
      var n = block.previousSibling;
      while (n && ((n.nodeType === 3 && !(n.nodeValue || '').trim()) || (n.nodeType === 1 && n.tagName === 'BR'))) n = n.previousSibling;
      if (isNonEmptyBullet(n)) prev = n;
    }
    enterPrevBlock = null;
    if (!prev) return false;
    if (block.nodeType === 1) {
      var hasInline = block.querySelector && block.querySelector('img, .dn-audio, a, b, strong, i, em, u, span, font');
      if (!(block.textContent || '').trim() && !hasInline) {
        block.innerHTML = '';
        block.textContent = BULLET_PREFIX;
        setCaretInBlock(block, 2);
      } else {
        var first = block.firstChild;
        if (first && first.nodeType === 1 && first.tagName === 'BR') block.removeChild(first);
        var tn = document.createTextNode(BULLET_PREFIX);
        block.insertBefore(tn, block.firstChild);
        var r = document.createRange();
        r.setStart(block, 1);
        r.collapse(true);
        sel.removeAllRanges();
        sel.addRange(r);
      }
    } else if (block.nodeType === 3) {
      block.nodeValue = BULLET_PREFIX + (block.nodeValue || '');
      var r3 = document.createRange();
      r3.setStart(block, Math.min(BULLET_PREFIX.length, block.nodeValue.length));
      r3.collapse(true);
      sel.removeAllRanges();
      sel.addRange(r3);
    } else {
      return false;
    }
    scheduleUndoCommit();
    scheduleSave();
    updateCounts();
    return true;
  }
  var slashIndex = 0;
  var slashBlock = null;
  function slashItems() {
    return Array.prototype.slice.call(document.querySelectorAll('#slashMenu .slash-item'));
  }
  function isSlashOpen() {
    var m = $('slashMenu');
    return !!(m && m.style.display !== 'none');
  }
  function selectSlashItem(idx) {
    var items = slashItems();
    if (!items.length) return;
    slashIndex = ((idx % items.length) + items.length) % items.length;
    items.forEach(function (it, i) {
      it.classList.toggle('sel', i === slashIndex);
      if (i === slashIndex && it.scrollIntoView) {
        try { it.scrollIntoView({ block: 'nearest' }); } catch (e) { }
      }
    });
  }
  function closeSlashMenu() {
    var m = $('slashMenu');
    if (!m || m.style.display === 'none') return;
    m.style.display = 'none';
    slashBlock = null;
    slashIndex = 0;
  }
  function openSlashMenu(block, rect) {
    var m = $('slashMenu');
    if (!m) return;
    slashBlock = block;
    slashIndex = 0;
    m.style.display = '';
    selectSlashItem(0);
    var mw = m.offsetWidth || 258, mh = m.offsetHeight || 320;
    var left = (rect ? rect.left : 40);
    var top = (rect ? rect.bottom + 6 : 80);
    left = Math.max(8, Math.min(left, window.innerWidth - mw - 8));
    if (top + mh > window.innerHeight - 8) top = Math.max(8, (rect ? rect.top : 80) - mh - 6);
    m.style.left = Math.round(left) + 'px';
    m.style.top = Math.round(top) + 'px';
  }
  function slashBlockText(block) {
    if (!block) return '';
    return blockPlainText(block).replace(/[\u200b\ufeff]/g, '').replace(/\u00a0/g, ' ');
  }
  function slashBlockEligible(block) {
    return !!(block && block.nodeType === 1 && /^(P|DIV)$/i.test(block.tagName) && !block.querySelector('img, .dn-audio, table'));
  }
  function openSlashOnBlock(block) {
    block.innerHTML = '';
    block.textContent = '/';
    setCaretInBlock(block, 1);
    var rc = block.getBoundingClientRect();
    openSlashMenu(block, { left: rc.left, top: rc.bottom, bottom: rc.bottom, right: rc.right });
    scheduleUndoCommit();
  }
  function tryOpenSlashMenu(e) {
    if (e.ctrlKey || e.metaKey || e.altKey) return false;
    var editor = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return false;
    var range = sel.getRangeAt(0);
    if (!range.collapsed || !editor.contains(range.startContainer)) return false;
    var block = blockFromRange(range);
    if (!block && range.startContainer === editor) {
      // 空文档或光标直接落在 editor 根节点：先补一个段落再触发
      var np = makeLine('');
      var ref = editor.childNodes[range.startOffset] || null;
      editor.insertBefore(np, ref);
      Array.prototype.slice.call(editor.childNodes).forEach(function (n) {
        if (n !== np && n.nodeType === 1 && n.nodeName === 'BR') editor.removeChild(n);
      });
      setCaretInBlock(np, 0);
      block = np;
    } else if (block && block.nodeType === 3) {
      // 浏览器有时直接把裸文本节点挂在 editor 下，只有空/占位符时转为段落
      var bare = (block.nodeValue || '').replace(/[\u200b\ufeff]/g, '');
      if (bare !== '' && bare !== '/' && bare !== '／') return false;
      var p2 = document.createElement('p');
      editor.replaceChild(p2, block);
      setCaretInBlock(p2, 0);
      block = p2;
    }
    if (!slashBlockEligible(block)) return false;
    if (slashBlockText(block).trim() !== '') return false;
    e.preventDefault();
    openSlashOnBlock(block);
    return true;
  }
  function applySlashCommand(cmd) {
    if (!cmd) return;
    var editor = $('editor');
    var block = slashBlock;
    closeSlashMenu();
    if (!block || !editor.contains(block)) return;
    // 去掉触发用的 /
    var rawText = blockPlainText(block);
    if (rawText.indexOf('/') === 0) removeLeadingChars(block, 1);
    var hasContent = !!(blockPlainText(block).trim() || (block.querySelector && block.querySelector('img, .dn-audio')));
    if (/^h[1-4]$/.test(cmd)) {
      var h = document.createElement(cmd);
      while (block.firstChild) h.appendChild(block.firstChild);
      if (!h.firstChild || (!blockPlainText(h).trim() && !h.querySelector('img, .dn-audio'))) h.innerHTML = '<br>';
      editor.replaceChild(h, block);
      setCaretInBlock(h, blockPlainText(h).length);
    } else if (cmd === 'ol' || cmd === 'ul') {
      var prefix = cmd === 'ol' ? '1. ' : BULLET_PREFIX;
      if (!hasContent) {
        block.innerHTML = '';
        block.textContent = prefix;
      } else {
        var br = block.querySelector(':scope > br');
        if (br && !blockPlainText(block).trim()) block.innerHTML = '';
        block.insertBefore(document.createTextNode(prefix), block.firstChild);
      }
      setCaretInBlock(block, prefix.length);
    } else if (cmd === 'hr') {
      var hr = document.createElement('hr');
      editor.replaceChild(hr, block);
      var afterHr = makeLine('');
      editor.insertBefore(afterHr, hr.nextSibling);
      setCaretInBlock(afterHr, 0);
    } else if (cmd === 'table') {
      var table = createDnTable(3, 3);
      editor.replaceChild(table, block);
      var afterTbl = makeLine('');
      editor.insertBefore(afterTbl, table.nextSibling);
      state.tblCtx = { table: table, cell: table.rows[0].cells[0] };
      state.tblAnchorCell = table.rows[0].cells[0];
      state.tblSel = [table.rows[0].cells[0]];
      editor.focus();
      placeCaretInCell(table.rows[0].cells[0], true);
      clearTableMarks();
      table.rows[0].cells[0].classList.add('cell-active');
    } else {
      return;
    }
    clearTableMarks();
    if (cmd === 'table') {
      state.tblCtx.cell.classList.add('cell-active');
    }
    updateTableBar();
    scheduleUndoCommit(); scheduleSave(); updateCounts();
  }

  // ---------- 表格编辑（多单元格合并 / 行列增删） ----------
  function createDnTable(rows, cols) {
    var table = document.createElement('table');
    table.className = 'dn-table';
    var tbody = document.createElement('tbody');
    for (var r = 0; r < rows; r++) {
      var tr = document.createElement('tr');
      for (var c = 0; c < cols; c++) {
        var td = document.createElement('td');
        td.innerHTML = '<br>';
        tr.appendChild(td);
      }
      tbody.appendChild(tr);
    }
    table.appendChild(tbody);
    return table;
  }
  function ensureCellEl(td) {
    if (!td) return;
    if (!td.childNodes.length || (!td.textContent && !td.querySelector('img, .dn-audio, br'))) td.innerHTML = '<br>';
  }
  function tableModel(table) {
    var rows = Array.prototype.slice.call(table.rows || table.querySelectorAll('tr'));
    var grid = [];
    var cells = [];
    rows.forEach(function (tr, r) {
      var c = 0;
      Array.prototype.forEach.call(tr.children, function (el) {
        if (!el || !/^(TD|TH)$/i.test(el.tagName)) return;
        if (!grid[r]) grid[r] = [];
        while (grid[r][c]) c++;
        var rs = Math.max(1, parseInt(el.getAttribute('rowspan') || '1', 10) || 1);
        var cs = Math.max(1, parseInt(el.getAttribute('colspan') || '1', 10) || 1);
        var cell = { el: el, r: r, c: c, rs: rs, cs: cs };
        for (var rr = r; rr < r + rs; rr++) {
          if (!grid[rr]) grid[rr] = [];
          for (var cc = c; cc < c + cs; cc++) grid[rr][cc] = cell;
        }
        cells.push(cell);
        c += cs;
      });
    });
    var C = 0;
    grid.forEach(function (row) { if (row) C = Math.max(C, row.length); });
    for (var r2 = 0; r2 < rows.length; r2++) {
      if (!grid[r2]) grid[r2] = [];
      for (var c2 = 0; c2 < C; c2++) if (!grid[r2][c2]) grid[r2][c2] = null;
    }
    return { table: table, rows: rows, R: rows.length, C: C, cells: cells, grid: grid };
  }
  function buildTableGrid(m) {
    var R = m.R || 0, C = m.C || 0;
    m.cells.forEach(function (c) {
      R = Math.max(R, c.r + c.rs);
      C = Math.max(C, c.c + c.cs);
    });
    var grid = [];
    for (var r = 0; r < R; r++) {
      grid[r] = [];
      for (var c = 0; c < C; c++) grid[r][c] = null;
    }
    m.cells.forEach(function (cell) {
      for (var rr = cell.r; rr < cell.r + cell.rs; rr++)
        for (var cc = cell.c; cc < cell.c + cell.cs; cc++) grid[rr][cc] = cell;
    });
    m.R = R; m.C = C; m.grid = grid;
  }
  function renderTableModel(m) {
    var tbody = document.createElement('tbody');
    for (var r = 0; r < m.R; r++) {
      var tr = document.createElement('tr');
      for (var c = 0; c < m.C; c++) {
        var cell = m.grid[r] && m.grid[r][c];
        if (!cell || cell.r !== r || cell.c !== c) continue;
        var el = cell.el;
        if (cell.rs > 1) el.setAttribute('rowspan', String(cell.rs)); else el.removeAttribute('rowspan');
        if (cell.cs > 1) el.setAttribute('colspan', String(cell.cs)); else el.removeAttribute('colspan');
        ensureCellEl(el);
        el.classList.remove('cell-sel', 'cell-active');
        tr.appendChild(el);
      }
      tbody.appendChild(tr);
    }
    m.table.innerHTML = '';
    m.table.appendChild(tbody);
  }
  function findModelCell(m, el) {
    if (!el) return null;
    for (var i = 0; i < m.cells.length; i++) if (m.cells[i].el === el) return m.cells[i];
    return null;
  }
  function cellAtGrid(m, r, c) {
    if (r < 0 || c < 0 || r >= m.R || c >= m.C) return null;
    return (m.grid[r] && m.grid[r][c]) || null;
  }
  function newEmptyCell(r, c) {
    var td = document.createElement('td');
    td.innerHTML = '<br>';
    return { el: td, r: r, c: c, rs: 1, cs: 1 };
  }
  function insertTableRow(m, at) {
    at = Math.max(0, Math.min(m.R, at));
    var oldR = m.R;
    m.cells.forEach(function (cell) {
      if (cell.r < at && cell.r + cell.rs > at) cell.rs++;
      else if (cell.r >= at) cell.r++;
    });
    m.R = oldR + 1;
    buildTableGrid(m); // 先把跨行单元格扩到新行，避免新单元格与合并格重叠
    for (var c = 0; c < m.C; c++) {
      if (!m.grid[at][c]) m.cells.push(newEmptyCell(at, c));
    }
    buildTableGrid(m);
  }
  function insertTableCol(m, at) {
    at = Math.max(0, Math.min(m.C, at));
    var oldC = m.C;
    m.cells.forEach(function (cell) {
      if (cell.c < at && cell.c + cell.cs > at) cell.cs++;
      else if (cell.c >= at) cell.c++;
    });
    m.C = oldC + 1;
    buildTableGrid(m);
    for (var r = 0; r < m.R; r++) {
      if (!m.grid[r][at]) m.cells.push(newEmptyCell(r, at));
    }
    buildTableGrid(m);
  }
  function deleteTableRow(m, r) {
    var kept = [];
    m.cells.forEach(function (cell) {
      if (cell.r === r) {
        if (cell.rs > 1) { cell.rs--; kept.push(cell); }
      } else if (cell.r < r && cell.r + cell.rs > r) {
        cell.rs--; kept.push(cell);
      } else if (cell.r > r) {
        cell.r--; kept.push(cell);
      } else kept.push(cell);
    });
    m.R = Math.max(0, m.R - 1);
    m.cells = kept;
    buildTableGrid(m);
  }
  function deleteTableCol(m, c) {
    var kept = [];
    m.cells.forEach(function (cell) {
      if (cell.c === c) {
        if (cell.cs > 1) { cell.cs--; kept.push(cell); }
      } else if (cell.c < c && cell.c + cell.cs > c) {
        cell.cs--; kept.push(cell);
      } else if (cell.c > c) {
        cell.c--; kept.push(cell);
      } else kept.push(cell);
    });
    m.C = Math.max(0, m.C - 1);
    m.cells = kept;
    buildTableGrid(m);
  }
  function mergeTableCells(m, selected) {
    if (!selected || selected.length < 2) return null;
    var minR = Infinity, minC = Infinity, maxR = -1, maxC = -1;
    selected.forEach(function (c) {
      minR = Math.min(minR, c.r); minC = Math.min(minC, c.c);
      maxR = Math.max(maxR, c.r + c.rs - 1); maxC = Math.max(maxC, c.c + c.cs - 1);
    });
    // 把与矩形相交的跨行/跨列单元格整个纳入，保证合并后仍是完整矩形
    var changed = true;
    while (changed) {
      changed = false;
      m.cells.forEach(function (cell) {
        var cr1 = cell.r + cell.rs - 1, cc1 = cell.c + cell.cs - 1;
        var hit = !(cr1 < minR || cell.r > maxR || cc1 < minC || cell.c > maxC);
        if (!hit) return;
        if (cell.r < minR) { minR = cell.r; changed = true; }
        if (cell.c < minC) { minC = cell.c; changed = true; }
        if (cr1 > maxR) { maxR = cr1; changed = true; }
        if (cc1 > maxC) { maxC = cc1; changed = true; }
      });
    }
    var top = null;
    m.cells.forEach(function (cell) { if (cell.r === minR && cell.c === minC) top = cell; });
    if (!top) return null;
    var keep = [];
    var carry = [];
    m.cells.forEach(function (cell) {
      if (cell === top) { keep.push(cell); return; }
      var inside = cell.r >= minR && cell.r <= maxR && cell.c >= minC && cell.c <= maxC;
      if (!inside) keep.push(cell);
      else if (cell.el && (cell.el.textContent.trim() || cell.el.querySelector('img, .dn-audio'))) carry.push(cell.el.innerHTML);
    });
    // 合并时把被并入单元格的内容保留到左上角单元格（换行分隔），避免文字丢失
    if (carry.length && top.el) {
      var topHas = !!(top.el.textContent.trim() || top.el.querySelector('img, .dn-audio'));
      if (!topHas) top.el.innerHTML = carry.join('<br>');
      else top.el.innerHTML += '<br>' + carry.join('<br>');
    }
    top.rs = maxR - minR + 1;
    top.cs = maxC - minC + 1;
    m.cells = keep;
    buildTableGrid(m);
    return top;
  }
  function clearTableMarks() {
    var editor = $('editor');
    if (!editor) return;
    Array.prototype.forEach.call(editor.querySelectorAll('td.cell-sel, th.cell-sel, td.cell-active, th.cell-active'), function (el) {
      el.classList.remove('cell-sel', 'cell-active');
    });
  }
  function placeCaretInCell(cell, toEnd) {
    if (!cell) return;
    ensureCellEl(cell);
    try { $('editor').focus({ preventScroll: true }); } catch (e) { }
    var range = document.createRange();
    range.selectNodeContents(cell);
    range.collapse(!toEnd);
    var sel = window.getSelection();
    sel.removeAllRanges(); sel.addRange(range);
  }
  function updateTableBar() {
    var bar = $('tableBar');
    if (!bar) return;
    var ctx = state.tblCtx;
    var show = !!(ctx && ctx.table && $('editor').contains(ctx.table));
    bar.style.display = show ? '' : 'none';
  }
  function syncTableCtxFromSelection() {
    var editor = $('editor');
    var sel = window.getSelection();
    if (!editor || !sel || !sel.rangeCount) { updateTableBar(); return; }
    var range = sel.getRangeAt(0);
    if (!editor.contains(range.startContainer)) { updateTableBar(); return; }
    var node = range.startContainer.nodeType === 3 ? range.startContainer.parentElement : range.startContainer;
    var cell = node && node.closest ? node.closest('td, th') : null;
    var table = cell && cell.closest('table.dn-table');
    if (!table) {
      if (state.tblCtx) clearTableMarks();
      state.tblCtx = null;
      updateTableBar();
      return;
    }
    if (!state.tblCtx || state.tblCtx.table !== table) {
      state.tblSel = null;
      state.tblCtx = { table: table, cell: cell };
      state.tblAnchorCell = cell;
    } else {
      state.tblCtx.cell = cell;
    }
    // 拖选/Shift 多选期间保持多格高亮，不覆盖选区
    if (!(state.tblSel && state.tblSel.length > 1) && !state.tblDrag) {
      clearTableMarks();
      state.tblSel = [cell];
      state.tblAnchorCell = cell;
      cell.classList.add('cell-active');
    }
    updateTableBar();
  }
  function setMultiTableSel(table, anchorEl, targetEl) {
    var m = tableModel(table);
    var ca = findModelCell(m, anchorEl), cb = findModelCell(m, targetEl);
    if (!ca || !cb) return;
    var r0 = Math.min(ca.r, cb.r), r1 = Math.max(ca.r + ca.rs - 1, cb.r + cb.rs - 1);
    var c0 = Math.min(ca.c, cb.c), c1 = Math.max(ca.c + ca.cs - 1, cb.c + cb.cs - 1);
    clearTableMarks();
    var selected = m.cells.filter(function (c) {
      return c.r <= r1 && c.r + c.rs - 1 >= r0 && c.c <= c1 && c.c + c.cs - 1 >= c0;
    });
    selected.forEach(function (c) { c.el.classList.add('cell-sel'); });
    anchorEl.classList.add('cell-active');
    state.tblCtx = { table: table, cell: anchorEl };
    state.tblSel = selected.map(function (c) { return c.el; });
    updateTableBar();
  }
  function insertTableAtCaret() {
    var editor = $('editor');
    var sel = window.getSelection();
    var range = sel && sel.rangeCount ? sel.getRangeAt(0) : null;
    var table = createDnTable(3, 3);
    var pAfter = makeLine('');
    if (range && editor.contains(range.startContainer)) {
      var node = range.startContainer.nodeType === 3 ? range.startContainer.parentElement : range.startContainer;
      var hostTable = node.closest && node.closest('table.dn-table');
      if (hostTable && editor.contains(hostTable)) {
        editor.insertBefore(table, hostTable.nextSibling);
        editor.insertBefore(pAfter, table.nextSibling);
      } else {
        var block = blockFromRange(range);
        if (block && editor.contains(block)) {
          if (block.nodeType === 1 && /^(P|DIV)$/i.test(block.tagName) && blockPlainText(block).trim() === '' && !block.querySelector('img, .dn-audio')) {
            editor.replaceChild(table, block);
            editor.insertBefore(pAfter, table.nextSibling);
          } else {
            editor.insertBefore(table, block.nextSibling);
            editor.insertBefore(pAfter, table.nextSibling);
          }
        } else {
          editor.appendChild(table);
          editor.appendChild(pAfter);
        }
      }
    } else {
      editor.appendChild(table);
      editor.appendChild(pAfter);
    }
    clearTableMarks();
    state.tblCtx = { table: table, cell: table.rows[0].cells[0] };
    state.tblAnchorCell = table.rows[0].cells[0];
    state.tblSel = [table.rows[0].cells[0]];
    placeCaretInCell(table.rows[0].cells[0], true);
    table.rows[0].cells[0].classList.add('cell-active');
    updateTableBar();
    scheduleUndoCommit(); scheduleSave(); updateCounts();
  }
  function doTableAction(act) {
    var ctx = state.tblCtx;
    var editor = $('editor');
    if (!ctx || !ctx.table || !editor.contains(ctx.table)) { toast('请先把光标放在表格内'); return; }
    var table = ctx.table;
    var m = tableModel(table);
    var active = findModelCell(m, ctx.cell) || m.cells[0];
    if (!active) return;
    var focusCell = null;
    if (act === 'merge') {
      var selEls = (state.tblSel && state.tblSel.length ? state.tblSel : [active.el]);
      var selCells = [];
      selEls.forEach(function (el) { var c = findModelCell(m, el); if (c) selCells.push(c); });
      if (selCells.length < 2) { toast('请先拖选多个单元格，或按住 Shift 点选，再点合并'); return; }
      var merged = mergeTableCells(m, selCells);
      if (!merged) { toast('合并失败，请重新选择单元格'); return; }
      renderTableModel(m);
      focusCell = merged;
      toast('已合并单元格');
    } else if (act === 'rowAbove') {
      var atR = active.r;
      insertTableRow(m, atR);
      renderTableModel(m);
      focusCell = cellAtGrid(m, atR, active.c);
    } else if (act === 'rowBelow') {
      var belowR = active.r + active.rs;
      insertTableRow(m, belowR);
      renderTableModel(m);
      focusCell = cellAtGrid(m, belowR, active.c);
    } else if (act === 'colLeft') {
      var atC = active.c;
      insertTableCol(m, atC);
      renderTableModel(m);
      focusCell = cellAtGrid(m, active.r, atC);
    } else if (act === 'colRight') {
      var rightC = active.c + active.cs;
      insertTableCol(m, rightC);
      renderTableModel(m);
      focusCell = cellAtGrid(m, active.r, rightC);
    } else if (act === 'delRow') {
      var delR = active.r;
      deleteTableRow(m, delR);
      if (!m.cells.length || m.R <= 0) { removeDnTable(table); return; }
      renderTableModel(m);
      focusCell = cellAtGrid(m, Math.min(delR, m.R - 1), Math.min(active.c, m.C - 1)) || m.cells[0];
    } else if (act === 'delCol') {
      var delC = active.c;
      deleteTableCol(m, delC);
      if (!m.cells.length || m.C <= 0) { removeDnTable(table); return; }
      renderTableModel(m);
      focusCell = cellAtGrid(m, Math.min(active.r, m.R - 1), Math.min(delC, m.C - 1)) || m.cells[0];
    } else if (act === 'delTable') {
      removeDnTable(table);
      return;
    } else {
      return;
    }
    clearTableMarks();
    if (focusCell) {
      state.tblCtx = { table: table, cell: focusCell.el };
      state.tblAnchorCell = focusCell.el;
      state.tblSel = [focusCell.el];
      placeCaretInCell(focusCell.el, true);
      focusCell.el.classList.add('cell-active');
    }
    updateTableBar();
    scheduleUndoCommit(); scheduleSave(); updateCounts();
  }
  function removeDnTable(table) {
    if (!table || !table.parentNode) return;
    var editor = $('editor');
    var p = makeLine('');
    editor.insertBefore(p, table.nextSibling);
    editor.removeChild(table);
    clearTableMarks();
    state.tblCtx = null; state.tblSel = null; state.tblAnchorCell = null;
    setCaretInBlock(p, 0);
    updateTableBar();
    scheduleUndoCommit(); scheduleSave(); updateCounts();
  }

  // ---------- 初始化 ----------
  function init() {
    var editor = $('editor');

    initFormatBar();
    initSidebar();
    initMobileNav();
    initFolds();
    state.tblCtx = null; state.tblSel = null; state.tblAnchorCell = null; state.tblDrag = null;

    // 输入法合成
    editor.addEventListener('compositionstart', function () { state.composing = true; });
    editor.addEventListener('compositionend', function () {
      state.composing = false;
      // 中文上屏后补一次重排（合成期间被跳过），同样按所在行保持光标不动
      renumberKeepingCaret();
      scheduleUndoCommit();
      scheduleSave(); updateCounts();
    });

    editor.addEventListener('keydown', function (e) {
      lastEnterMods = { shift: e.shiftKey, ctrl: e.ctrlKey, alt: e.altKey, meta: e.metaKey, ts: Date.now() };
      var k = e.key.toLowerCase();
      // 斜杠菜单键位优先：↑↓ 选择、Enter/Tab 确认、Esc 取消
      if (isSlashOpen()) {
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
          e.preventDefault();
          selectSlashItem(slashIndex + (e.key === 'ArrowDown' ? 1 : -1));
          return;
        }
        if (e.key === 'Enter' || e.key === 'Tab') {
          e.preventDefault();
          var sitems = slashItems();
          var cur = sitems[slashIndex];
          applySlashCommand(cur && cur.getAttribute('data-cmd'));
          return;
        }
        if (e.key === 'Escape') { e.preventDefault(); closeSlashMenu(); return; }
      }
      if ((e.ctrlKey || e.metaKey) && k === 'z') {
        e.preventDefault();
        if (e.shiftKey) doRedo(); else doUndo();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && k === 'y') { e.preventDefault(); doRedo(); return; }
      var slashKey = e.key === '/' || e.key === '／' || e.code === 'Slash' || e.code === 'NumpadDivide' || e.keyCode === 191 || e.keyCode === 111;
      if (slashKey && !e.ctrlKey && !e.metaKey && !e.altKey && !e.isComposing && e.keyCode !== 229) {
        if (tryOpenSlashMenu(e)) return;
      }
      if (e.key === 'Enter' || e.keyCode === 13) { markEnterPending(); handleEnter(e); }
      if (e.key === 'Backspace' || e.keyCode === 8) handleBackspace(e);
      if ((e.ctrlKey || e.metaKey) && k === 'b') { e.preventDefault(); document.execCommand('bold'); scheduleUndoCommit(); syncFormatButtons(); }
      if ((e.ctrlKey || e.metaKey) && k === 'u') { e.preventDefault(); document.execCommand('underline'); scheduleUndoCommit(); syncFormatButtons(); }
      if ((e.ctrlKey || e.metaKey) && k === 's') { e.preventDefault(); saveNow(); }
    });
    // 部分手机浏览器 / WebView 软键盘的回车不派发可识别的 keydown（key=Unidentified、keyCode=229），
    // 只触发 beforeinput(insertParagraph/insertLineBreak)。这里兜底调用同一个换行处理，
    // 保证无序/有序列表回车仍能续圆点/续编号；若 keydown 已处理并 preventDefault，本事件不会触发。
    editor.addEventListener('beforeinput', function (e) {
      if (e.inputType !== 'insertParagraph' && e.inputType !== 'insertLineBreak') return;
      var m = lastEnterMods;
      if (m && Date.now() - m.ts < 800 && (m.shift || m.ctrl || m.alt || m.meta)) return;
      // beforeinput 已经明确是换行，不再被 isComposing/state.composing 拦掉
      markEnterPending();
      handleEnter(e, true);
    });
    editor.addEventListener('input', function (e) {
      // 输入法/软键盘偶发不触发 compositionend，input 非合成时顺手复位，避免状态卡住
      if (e && e.isComposing === false) state.composing = false;
      if (state.applyingUndo || state.applyingRemote) return;
      // 最后一道兜底：浏览器默认换行已发生时，如果上一行是非空圆点行，自动给新行补「· 」前缀
      if (tryBulletContinuationAfterEnter(e)) {
        if (isSlashOpen()) closeSlashMenu();
        return;
      }
      if (isSlashOpen()) {
        if (!slashBlock || !editor.contains(slashBlock) || blockPlainText(slashBlock) !== '/') closeSlashMenu();
      }
      // 输入法/软键盘可能吞掉 keydown，只在光标所在行恰好输入了 / 时兜底打开菜单
      if (!isSlashOpen() && !state.composing) {
        var sel = window.getSelection();
        if (sel && sel.rangeCount) {
          var rng = sel.getRangeAt(0);
          if (rng.collapsed && editor.contains(rng.startContainer)) {
            var blk = blockFromRange(rng);
            var stxt = '';
            if (blk) stxt = (blk.nodeType === 3 ? (blk.nodeValue || '') : slashBlockText(blk)).replace(/[\u200b\ufeff]/g, '').trim();
            if (blk && (stxt === '/' || stxt === '／') && (blk.nodeType === 3 || slashBlockEligible(blk))) {
              var target = blk;
              if (target.nodeType === 3) {
                var tp = document.createElement('p');
                editor.replaceChild(tp, target);
                setCaretInBlock(tp, 0);
                target = tp;
              }
              openSlashOnBlock(target);
            }
          }
        }
      }
      // 删除行后自动递减：输入/删除时做一次全文重排，但按所在行保持光标位置不动。
      // 输入法合成期间跳过，避免打断；合成结束后由 compositionend 补一次。
      if (!state.composing) {
        renumberKeepingCaret();
      }
      scheduleUndoCommit();
      scheduleSave(); updateCounts();
    });
    editor.addEventListener('paste', handlePaste);
    editor.addEventListener('contextmenu', showContextMenu);
    editor.addEventListener('click', function (e) {
      var a = e.target.closest ? e.target.closest('a') : null;
      if (a && a.href) { e.preventDefault(); window.open(a.href, '_blank', 'noopener'); }
    });
    editor.addEventListener('scroll', closeSlashMenu);

    // 表格单元格选择：普通点击选单格；Shift 点选或按住拖选多格
    editor.addEventListener('mousedown', function (e) {
      if (e.button !== 0) return;
      var cell = e.target.closest ? e.target.closest('td, th') : null;
      var table = cell && cell.closest ? cell.closest('table.dn-table') : null;
      if (!table) return;
      closeSlashMenu();
      if (e.shiftKey && state.tblAnchorCell && table.contains(state.tblAnchorCell)) {
        e.preventDefault();
        setMultiTableSel(table, state.tblAnchorCell, cell);
        state.tblDrag = null;
        return;
      }
      state.tblAnchorCell = cell;
      state.tblDrag = { table: table, anchor: cell, moved: false };
      clearTableMarks();
      state.tblCtx = { table: table, cell: cell };
      state.tblSel = [cell];
      cell.classList.add('cell-active');
      updateTableBar();
    });
    editor.addEventListener('mouseover', function (e) {
      if (!state.tblDrag) return;
      var cell = e.target.closest ? e.target.closest('td, th') : null;
      if (!cell || !state.tblDrag.table.contains(cell) || cell === state.tblDrag.anchor) return;
      state.tblDrag.moved = true;
      state.tblDrag.table.classList.add('cell-drag');
      try { window.getSelection().removeAllRanges(); } catch (err) { }
      setMultiTableSel(state.tblDrag.table, state.tblDrag.anchor, cell);
    });
    document.addEventListener('mouseup', function () {
      if (!state.tblDrag) return;
      var d = state.tblDrag;
      state.tblDrag = null;
      d.table.classList.remove('cell-drag');
      if (d.moved) {
        state.tblCtx = { table: d.table, cell: d.anchor };
        updateTableBar();
      }
    });
    document.addEventListener('selectionchange', function () {
      if (state.applyingUndo || state.applyingRemote) return;
      if (state.tblDrag && state.tblDrag.moved) return;
      syncTableCtxFromSelection();
    });
    // 表格工具栏
    document.querySelectorAll('#tableBar .tbl-btn').forEach(function (btn) {
      btn.addEventListener('mousedown', function (e) { e.preventDefault(); });
      btn.addEventListener('click', function () {
        haptic(8);
        doTableAction(btn.getAttribute('data-tbl'));
      });
    });
    if ($('tableBtn')) $('tableBtn').addEventListener('mousedown', function (e) { e.preventDefault(); });
    if ($('tableBtn')) $('tableBtn').addEventListener('click', function () { haptic(8); insertTableAtCaret(); });
    // 斜杠菜单项
    document.querySelectorAll('#slashMenu .slash-item').forEach(function (it, idx) {
      it.addEventListener('mousedown', function (e) { e.preventDefault(); });
      it.addEventListener('mouseenter', function () { selectSlashItem(idx); });
      it.addEventListener('click', function () { applySlashCommand(it.getAttribute('data-cmd')); });
    });
    window.addEventListener('resize', closeSlashMenu);

    // 右键菜单项（编辑器）
    document.querySelectorAll('#contextMenu .cm-item').forEach(function (it) {
      it.addEventListener('click', function () { contextAction(it.getAttribute('data-act')); });
    });
    // 右键菜单项（速记笔记）
    document.querySelectorAll('#dateContextMenu .cm-item').forEach(function (it) {
      it.addEventListener('click', function () {
        var key = state.dateCtxKey;
        hideDateContextMenu();
        var act = it.getAttribute('data-act');
        if (act === 'moveTime') openMoveTime(key);
        else if (act === 'deleteNote') deleteNoteItem(key);
      });
    });
    document.addEventListener('click', function (e) {
      if (!e.target.closest || !e.target.closest('#contextMenu')) hideContextMenu();
      if (!e.target.closest || !e.target.closest('#dateContextMenu')) hideDateContextMenu();
      if (!e.target.closest || !e.target.closest('#slashMenu')) closeSlashMenu();
    });

    // 顶栏按钮
    $('themeBtn').addEventListener('click', function () {
      state.settings.theme = isDark() ? 'light' : 'dark';
      post('/api/settings', state.settings).then(applyTheme);
    });
    $('settingsBtn').addEventListener('click', openSettings);
    $('closeSettings').addEventListener('click', function () { haptic(8); closeSettings(); });
    $('settingsBackBtn').addEventListener('click', function () { haptic(8); showSettingsIndex(); });
    $('saveSettings').addEventListener('click', function () { haptic(12); saveSettings(); });
    $('applyDataDir').addEventListener('click', applyDataDir);
    if ($('copyAccessKey')) $('copyAccessKey').addEventListener('click', copyAccessKey);
    if ($('copyWinDownload')) $('copyWinDownload').addEventListener('click', copyWinDownload);
    if ($('copyFeedbackLink')) $('copyFeedbackLink').addEventListener('click', copyFeedbackLink);
    // 意见反馈弹窗
    if ($('openFeedbackBtn')) $('openFeedbackBtn').addEventListener('click', function () { haptic(8); openFeedback(); });
    if ($('feedbackClose')) $('feedbackClose').addEventListener('click', function () { haptic(8); closeFeedback(); });
    if ($('feedbackMask')) $('feedbackMask').addEventListener('click', closeFeedback);
    if ($('feedbackSubmit')) $('feedbackSubmit').addEventListener('click', feedbackSubmit);
    if ($('feedbackGithub')) $('feedbackGithub').addEventListener('click', feedbackOpenGithub);
    if ($('feedbackCopy')) $('feedbackCopy').addEventListener('click', feedbackCopy);
    document.querySelectorAll('#feedbackTypeSeg button').forEach(function (b) {
      b.addEventListener('click', function () {
        document.querySelectorAll('#feedbackTypeSeg button').forEach(function (x) { x.classList.remove('active'); });
        b.classList.add('active');
      });
    });
    if ($('feedbackDesc')) $('feedbackDesc').addEventListener('input', function () {
      $('feedbackCount').textContent = this.value.length + ' / 2000';
      feedbackResetSubmitted();
    });
    ['feedbackTitle', 'feedbackContact'].forEach(function (id) {
      var el = $(id);
      if (el) el.addEventListener('input', feedbackResetSubmitted);
    });
    document.querySelectorAll('#themeSeg button').forEach(function (b) {
      b.addEventListener('click', function () {
        document.querySelectorAll('#themeSeg button').forEach(function (x) { x.classList.remove('active'); });
        b.classList.add('active');
        // 点击即预览并保存主题，避免点了「深色」却毫无变化、还要再找保存按钮
        state.settings.theme = b.getAttribute('data-v') || 'light';
        applyTheme();
        renderStickyList();
        post('/api/settings', state.settings).catch(function () { });
      });
    });
    document.querySelectorAll('#iconSeg button').forEach(function (b) {
      b.addEventListener('click', function () {
        document.querySelectorAll('#iconSeg button').forEach(function (x) { x.classList.remove('active'); });
        b.classList.add('active');
      });
    });
    $('addRuleBtn').addEventListener('click', function () {
      state.settings.rules.push({ name: '新规则', template: '{n}.', start: 1, enabled: true });
      renderRules();
    });
    $('paperColor').addEventListener('change', function () {
      state.settings.paper_color = this.value; applyTheme();
    });

    $('linkBtn').addEventListener('click', function () {
      askPrompt({ title: '插入链接', label: '输入网址或邮箱：', placeholder: 'https://example.com 或 name@example.com' }, function (url) {
        if (!url) return;
        url = url.trim();
        var href = /^https?:\/\//i.test(url) ? url : (/^www\./i.test(url) ? 'https://' + url : (/@/.test(url) ? 'mailto:' + url : 'https://' + url));
        var a = document.createElement('a');
        a.href = href; a.textContent = url; a.target = '_blank'; a.rel = 'noopener';
        insertNode(a); scheduleUndoCommit(); scheduleSave(); updateCounts();
      });
    });
    $('clearBtn').addEventListener('click', function () {
      confirm('确定清空当天的全部内容吗？此操作不可撤销。', function () {
        $('editor').innerHTML = '';
        state.dirty = true; updateCounts(); saveNow();
      });
    });
    $('newBtn').addEventListener('click', function () {
      newNote();
    });

    // 搜索 / 年月日筛选 / 日历 / 便签
    $('searchInput').addEventListener('input', function () { doSearch(this.value); });
    $('filterYear').addEventListener('change', onFilterChanged);
    $('filterMonth').addEventListener('change', onFilterChanged);
    $('filterDay').addEventListener('change', onFilterChanged);
    $('calBtn').addEventListener('click', toggleCalendar);
    $('calPrev').addEventListener('click', function () {
      if (!state.calMonth) return;
      var p = state.calMonth.split('-'); var d = new Date(parseInt(p[0], 10), parseInt(p[1], 10) - 2, 1);
      state.calMonth = d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0');
      renderCalendar();
    });
    $('calNext').addEventListener('click', function () {
      if (!state.calMonth) return;
      var p = state.calMonth.split('-'); var d = new Date(parseInt(p[0], 10), parseInt(p[1], 10), 1);
      state.calMonth = d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0');
      renderCalendar();
    });
    $('newStickyBtn').addEventListener('click', newSticky);

    // 待办事件
    if ($('newTodoBtn')) $('newTodoBtn').addEventListener('click', newTodoPage);
    if ($('todoAddBtn')) $('todoAddBtn').addEventListener('click', addTodoFromInput);
    if ($('todoInput')) $('todoInput').addEventListener('keydown', function (e) {
      if (e.key === 'Enter') { e.preventDefault(); addTodoFromInput(); }
    });
    if ($('todoRenameBtn')) $('todoRenameBtn').addEventListener('click', function () {
      var p = curTodoPage(); if (p) renameTodoPage(p);
    });
    if ($('todoDeleteBtn')) $('todoDeleteBtn').addEventListener('click', function () {
      var p = curTodoPage(); if (p) deleteTodoPage(p);
    });
    if ($('todoNotifyBtn')) $('todoNotifyBtn').addEventListener('click', onTodoNotifyBtn);
    if ($('todoRemindOk')) $('todoRemindOk').addEventListener('click', submitTodoRemind);
    if ($('todoRemindClear')) $('todoRemindClear').addEventListener('click', clearTodoRemind);
    if ($('todoRemindCancel')) $('todoRemindCancel').addEventListener('click', closeTodoRemind);
    if ($('todoRemindClose')) $('todoRemindClose').addEventListener('click', closeTodoRemind);
    if ($('todoRemindPanel')) {
      var rmMask = $('todoRemindPanel').querySelector('.modal-mask');
      if (rmMask) rmMask.addEventListener('click', closeTodoRemind);
    }

    // 通用输入弹窗
    $('promptClose').addEventListener('click', function () { closePrompt(null); });
    $('promptCancel').addEventListener('click', function () { closePrompt(null); });
    $('promptOk').addEventListener('click', submitPrompt);
    $('promptInput').addEventListener('keydown', function (e) {
      if (e.key === 'Enter') { e.preventDefault(); submitPrompt(); }
      else if (e.key === 'Escape') { e.preventDefault(); closePrompt(null); }
    });

    // 应用锁
    $('lockNowBtn').addEventListener('click', function () {
      if (state.settings && state.settings.app_lock_enabled && state.settings.app_lock_hash) showAppLock();
    });
    $('appLockBtn').addEventListener('click', tryAppUnlock);
    $('appLockInput').addEventListener('keydown', function (e) {
      if (e.key === 'Enter') { e.preventDefault(); tryAppUnlock(); }
    });
    $('setPinBtn').addEventListener('click', function () { haptic(8); setAppPinFlow(); });
    document.querySelectorAll('#lockSeg button').forEach(function (b) {
      b.addEventListener('click', function () {
        document.querySelectorAll('#lockSeg button').forEach(function (x) { x.classList.remove('active'); });
        b.classList.add('active');
        if (b.getAttribute('data-v') === 'on' && !(state.settings && state.settings.app_lock_hash)) {
          setAppPinFlow();
        }
      });
    });

    // 便签样式分段按钮（即时预览）
    document.querySelectorAll('#stickyStyleSeg button').forEach(function (b) {
      b.addEventListener('click', function () {
        document.querySelectorAll('#stickyStyleSeg button').forEach(function (x) { x.classList.remove('active'); });
        b.classList.add('active');
        if (state.settings) {
          state.settings.sticky_style = b.getAttribute('data-v') || 'list';
          renderStickyList();
        }
      });
    });

    // 单篇加密 / 音频 / 备份
    $('noteLockBtn').addEventListener('click', function () { haptic(8); toggleCurrentLock(); });
    $('audioBtn').addEventListener('click', function () { $('audioFileInput').click(); });
    $('audioFileInput').addEventListener('change', function () {
      var f = this.files && this.files[0];
      this.value = '';
      if (!f) return;
      // 部分手机浏览器 / 特殊格式（wma、opus 等）拿不到 audio/* MIME（type 为空或 octet-stream），
      // 改为同时按扩展名兜底识别并补出 MIME，保证写入的 data URI 是 data:audio/...，
      // 否则 Windows 端 / 其它端回读时会当成未知附件而显示不出来。
      var AUDIO_MIME = { mp3: 'audio/mpeg', wav: 'audio/wav', m4a: 'audio/mp4', m4b: 'audio/mp4',
        ogg: 'audio/ogg', oga: 'audio/ogg', opus: 'audio/ogg', flac: 'audio/flac',
        aac: 'audio/aac', wma: 'audio/x-ms-wma', webm: 'audio/webm' };
      var extMatch = /\.([a-z0-9]+)$/i.exec(f.name || '');
      var ext = extMatch ? extMatch[1].toLowerCase() : '';
      var audioMime = /^audio\//i.test(f.type || '') ? f.type : (AUDIO_MIME[ext] || '');
      if (!audioMime) { toast('请选择音频文件'); return; }
      if (f.size > 20 * 1024 * 1024) { toast('音频文件过大（最大 20MB）'); return; }
      var blob = (f.type === audioMime) ? f : new Blob([f], { type: audioMime });
      var reader = new FileReader();
      reader.onload = function () {
        try { insertAudioSpan(String(reader.result || ''), f.name || '音频'); }
        catch (e) { toast('插入音频失败：' + e.message); }
      };
      reader.onerror = function () { toast('读取音频失败'); };
      reader.readAsDataURL(blob);
    });
    $('exportBackupBtn').addEventListener('click', exportBackup);
    $('importBackupBtn').addEventListener('click', function () { $('importBackupFile').click(); });
    $('importBackupFile').addEventListener('change', function () {
      var f = this.files && this.files[0];
      this.value = '';
      if (f) importBackupFile(f);
    });

    $('confirmCancel').addEventListener('click', function () { $('confirmPanel').style.display = 'none'; });
    $('confirmOk').addEventListener('click', function () {
      $('confirmPanel').style.display = 'none';
      if (state.confirmCb) state.confirmCb();
    });
    // 调整时间弹窗
    $('moveTimeClose').addEventListener('click', closeMoveTime);
    $('moveTimeCancel').addEventListener('click', closeMoveTime);
    $('moveTimeOk').addEventListener('click', doMoveTime);

    // 离开前保存
    window.addEventListener('beforeunload', function () { if (state.dirty) saveNow(); flushTodoSave(); });
    // iOS / 移动端从后台切走或关闭页面时，再补一次立即保存
    window.addEventListener('pagehide', function () { if (state.dirty) saveNow(); flushTodoSave(); });

    // 离开后自动锁定：切到后台/其它应用视为离开；回到前台时超时则已锁回占位
    document.addEventListener('visibilitychange', function () {
      if (document.hidden) { if (state.dirty) saveNow(); markCurrentLeft(); }
      else resumeFromAway();
    });
    state.autoLockTimer = setInterval(pruneItemPasswords, 5000);

    // 跟随系统主题变化
    if (window.matchMedia) {
      window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', function () {
        if (state.settings && state.settings.theme === 'system') applyTheme();
      });
    }

    // 每 2 秒检查一次对端是否修改了当前笔记
    state.syncTimer = setInterval(checkRemoteChange, 2000);

    // 加载设置 + 日期
    api('/api/settings').then(function (s) {
      state.settings = s;
      applyTheme();
      if (s.app_lock_enabled && s.app_lock_hash) showAppLock();
      return Promise.all([loadDates(), loadStickies(), loadTodos()]);
    }).then(function () {
      switchDate(todayStr());
    });

    // 暴露给测试
    window.__dn = { state: state, AN: AN, saveNow: saveNow, switchDate: switchDate, doSearch: doSearch,
                    newNote: newNote, loadDates: loadDates, openSticky: openSticky,
                    toggleCalendar: toggleCalendar, setSectionCollapsed: setSectionCollapsed,
                    setMobileTab: setMobileTab, openDatesSheet: openDatesSheet, positionNavIndicator: positionNavIndicator,
                    openSettingsFromNav: openSettingsFromNav, closeSettings: closeSettings,
                    deleteNoteItem: deleteNoteItem, openMoveTime: openMoveTime, doMoveTime: doMoveTime,
                    handleEnter: handleEnter, handleBackspace: handleBackspace,
                    toggleCurrentLock: toggleCurrentLock, askPrompt: askPrompt, submitPrompt: submitPrompt,
                    exportBackup: exportBackup, insertAudioSpan: insertAudioSpan,
                    showAppLock: showAppLock, hideAppLock: hideAppLock, tryAppUnlock: tryAppUnlock,
                    renderStickyList: renderStickyList, setAppPinFlow: setAppPinFlow,
                    showSettingsIndex: showSettingsIndex, showSettingsGroup: showSettingsGroup,
                    pruneItemPasswords: pruneItemPasswords, markCurrentLeft: markCurrentLeft,
                    loadTodos: loadTodos, openTodoPage: openTodoPage, newTodoPage: newTodoPage,
                    addTodoFromInput: addTodoFromInput, toggleTodoItem: toggleTodoItem,
                    openTodoRemind: openTodoRemind, submitTodoRemind: submitTodoRemind,
                    checkTodoReminders: checkTodoReminders, curTodoPage: curTodoPage };
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
