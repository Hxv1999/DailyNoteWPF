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
    var m = location.pathname.match(/^(\/app\/dailynote)(?:\/|$)/);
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
      '<input id="dnLoginToken" type="password" placeholder="访问密钥" style="width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #d8e1ec;border-radius:9px;font-size:14px">' +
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
    document.getElementById('dnLoginToken').onkeydown = function (e) { if (e.key === 'Enter') submit(); };
    document.getElementById('dnLoginToken').focus();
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

  function loadDates() {
    return api('/api/dates').then(function (r) {
      state.dates = r.dates || [];
      state.keys = r.keys || state.dates.slice();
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
      var keys = r.keys || [];
      if (keys.join('|') !== (state.keys || []).join('|')) {
        state.keys = keys;
        state.dates = r.dates || [];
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
  function getLines() {
    // 编辑器内的每个块级元素（p/div）视为一行，img 用占位符表示
    var lines = [];
    var editor = $('editor');
    Array.prototype.forEach.call(editor.childNodes, function (node) {
      if (node.nodeType === 1 && (node.tagName === 'P' || node.tagName === 'DIV')) {
        lines.push(node.innerText.replace(/\n/g, ' '));
      } else if (node.nodeType === 3 && node.nodeValue) {
        lines.push(node.nodeValue);
      }
    });
    if (lines.length === 0) lines.push(editor.innerText || '');
    return lines;
  }
  // 纯文本镜像：按块级元素逐行拼接，每行之间只放一个 \n。
  // 不能用 editor.innerText —— 浏览器会在每个 <p> 之间插入两个 \n，
  // Windows 端读到后每个空行都会显示成一个多余空段落。
  function editorPlainText() {
    var editor = $('editor');
    var lines = [];
    Array.prototype.forEach.call(editor.childNodes, function (node) {
      if (node.nodeType === 1 && (node.tagName === 'P' || node.tagName === 'DIV')) {
        lines.push(blockText(node));
      } else if (node.nodeType === 3 && node.nodeValue) {
        lines.push(node.nodeValue.replace(/\s+$/, ''));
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
    var oldPrefix = (pos && pos.block) ? AN.leadingNumberLength(blockPlainText(pos.block), rules()) : 0;
    renumberEditor();
    if (pos && pos.block && $('editor').contains(pos.block)) {
      var newPrefix = AN.leadingNumberLength(blockPlainText(pos.block), rules());
      var off = pos.offset;
      if (oldPrefix > 0 && newPrefix > 0 && off >= oldPrefix) off = newPrefix + (off - oldPrefix);
      restoreCaretPos({ block: pos.block, offset: off });
    }
  }

  function handleEnter(e) {
    if (e.ctrlKey || e.shiftKey || e.altKey) return;
    // 输入法合成期间不处理（keyCode 229 / isComposing 是浏览器标准标志）。
    if (e.isComposing || e.keyCode === 229) return;
    state.composing = false;

    var editor = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return;
    var range = sel.getRangeAt(0);
    if (!editor.contains(range.startContainer)) return;
    if (!range.collapsed) return; // 有选区时交给浏览器默认行为

    var block = range.startContainer;
    while (block && block.parentNode !== editor) block = block.parentNode;
    if (!block) return;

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
      if (!p) { p = makeLine(''); editor.appendChild(p); }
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
      $('dataDirInput').value = d.share_base || '';
      var sel = $('dirSelect');
      sel.innerHTML = '<option value="">（不启用共享同步）</option>';
      (d.dirs || []).forEach(function (dir) {
        var opt = document.createElement('option');
        opt.value = dir; opt.textContent = dir;
        if (dir === d.share_base) opt.selected = true;
        sel.appendChild(opt);
      });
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
    var p = $('dataDirInput').value.trim();
    return post('/api/data-dir', { path: p }).then(function (r) {
      if (!r || !r.ok) throw new Error((r && r.error) || '未知错误');
      if (state.settings) state.settings.share_dir = p;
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
    var dirP = $('dataDirInput').value.trim();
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

  // ---------- 侧栏折叠（竖屏/窄屏自动收缩） ----------
  var narrowQuery = window.matchMedia ? window.matchMedia('(max-width: 700px)') : null;
  function isNarrow() { return narrowQuery ? narrowQuery.matches : (window.innerWidth <= 700); }
  function setSidebarCollapsed(collapsed) {
    var sb = $('sidebar');
    var mask = $('sidebarMask');
    if (!sb) return;
    sb.classList.toggle('collapsed', !!collapsed);
    if (mask) mask.classList.toggle('show', isNarrow() && !collapsed);
    // 侧栏中间把手同步：收起态贴左沿、箭头 ›；展开态贴侧栏右沿、箭头 ‹
    var handle = $('sidebarHandle');
    if (handle) {
      handle.classList.toggle('collapsed', !!collapsed);
      handle.textContent = collapsed ? '›' : '‹';
      handle.title = collapsed ? '展开侧栏' : '收起侧栏';
    }
  }
  function initSidebar() {
    var mask = $('sidebarMask');
    // 初始：窄屏收起，宽屏展开
    setSidebarCollapsed(isNarrow());
    var handle = $('sidebarHandle');
    if (handle) handle.addEventListener('click', function () {
      var sb = $('sidebar');
      setSidebarCollapsed(!sb.classList.contains('collapsed'));
    });
    if (mask) mask.addEventListener('click', function () { setSidebarCollapsed(true); });
    // 窗口尺寸变化：宽窄切换时同步默认状态
    var onResize = function () {
      setSidebarCollapsed(isNarrow());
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
    ind.style.transform = 'translateX(' + item.offsetLeft + 'px)';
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
  function initMobileNav() {
    var nav = $('mobileNav');
    if (!nav) return;
    document.body.setAttribute('data-mtab', state.mtab || 'notes');
    nav.querySelectorAll('.mnav-item').forEach(function (btn) {
      btn.addEventListener('click', function () {
        var tab = btn.getAttribute('data-mtab');
        haptic(10);
        if (tab === 'settings') { openSettingsFromNav(); return; }
        setMobileTab(tab);
      });
    });
    var openDates = $('openDatesBtn');
    if (openDates) openDates.addEventListener('click', function () { haptic(8); openDatesSheet(); });
    var backStickies = $('backStickiesBtn');
    if (backStickies) backStickies.addEventListener('click', function () { haptic(8); state.stickyView = 'list'; setMobileTab('stickies'); });
    var backDates = $('datesBackBtn');
    if (backDates) backDates.addEventListener('click', function () { haptic(8); setMobileTab('notes'); });
    positionNavIndicator(state.mtab || 'notes');
    // 手机端软键盘适配：页面高度锁定为无键盘时的完整高度，键盘直接覆盖在下方，
    // 编辑区与底部导航都不随软键盘弹出而压缩、上移（安卓 WebView / iPhone 统一）。
    (function () {
      var lockedH = 0;
      var raf = 0;
      var applyHeight = function () {
        raf = 0;
        if (!isNarrow()) {
          document.documentElement.style.removeProperty('--app-h');
          document.body.classList.remove('kb-open');
          lockedH = 0;
          return;
        }
        var ih = window.innerHeight || 0;
        var vh = window.visualViewport ? window.visualViewport.height : ih;
        var full = Math.max(ih, vh);
        // 仅首次或键盘收起、视口基本恢复时更新基线；键盘弹出期间保持锁定不变
        if (!lockedH || full >= lockedH * 0.92) {
          lockedH = full;
          document.documentElement.style.setProperty('--app-h', Math.round(lockedH) + 'px');
        }
        document.body.classList.remove('kb-open');
        positionNavIndicator();
      };
      var schedule = function () { if (!raf) raf = window.requestAnimationFrame(applyHeight); };
      window.addEventListener('resize', schedule);
      window.addEventListener('orientationchange', function () {
        lockedH = 0;
        setTimeout(applyHeight, 350);
      });
      if (window.visualViewport) {
        window.visualViewport.addEventListener('resize', schedule);
        window.visualViewport.addEventListener('scroll', schedule);
      }
      applyHeight();
    })();
  }

  // ---------- 速记笔记 / 便签分组折叠（带动画） ----------
  function setSectionCollapsed(kind, collapsed) {
    var wrap = $(kind + 'Wrap');
    var btn = $(kind + 'ToggleBtn');
    if (!wrap) return;
    wrap.classList.toggle('collapsed', !!collapsed);
    if (btn) {
      btn.textContent = collapsed ? '▸' : '▾';
      var kindLabel = kind === 'date' ? '速记笔记' : (kind === 'sticky' ? '便签' : '待办');
      btn.title = (collapsed ? '展开' : '收起') + kindLabel;
    }
  }
  function initFolds() {
    $('dateToggleBtn').addEventListener('click', function () {
      setSectionCollapsed('date', !$('dateWrap').classList.contains('collapsed'));
    });
    $('stickyToggleBtn').addEventListener('click', function () {
      setSectionCollapsed('sticky', !$('stickyWrap').classList.contains('collapsed'));
    });
    if ($('todoToggleBtn')) $('todoToggleBtn').addEventListener('click', function () {
      setSectionCollapsed('todo', !$('todoWrap').classList.contains('collapsed'));
    });
  }

  // ---------- 初始化 ----------
  function init() {
    var editor = $('editor');

    initFormatBar();
    initSidebar();
    initMobileNav();
    initFolds();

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
      var k = e.key.toLowerCase();
      if ((e.ctrlKey || e.metaKey) && k === 'z') {
        e.preventDefault();
        if (e.shiftKey) doRedo(); else doUndo();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && k === 'y') { e.preventDefault(); doRedo(); return; }
      if (e.key === 'Enter') handleEnter(e);
      if (e.key === 'Backspace') handleBackspace(e);
      if ((e.ctrlKey || e.metaKey) && k === 'b') { e.preventDefault(); document.execCommand('bold'); scheduleUndoCommit(); syncFormatButtons(); }
      if ((e.ctrlKey || e.metaKey) && k === 'u') { e.preventDefault(); document.execCommand('underline'); scheduleUndoCommit(); syncFormatButtons(); }
      if ((e.ctrlKey || e.metaKey) && k === 's') { e.preventDefault(); saveNow(); }
    });
    editor.addEventListener('input', function () {
      if (state.applyingUndo || state.applyingRemote) return;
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
    $('dirSelect').addEventListener('change', function () { $('dataDirInput').value = this.value; });
    document.querySelectorAll('#themeSeg button').forEach(function (b) {
      b.addEventListener('click', function () {
        document.querySelectorAll('#themeSeg button').forEach(function (x) { x.classList.remove('active'); });
        b.classList.add('active');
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
