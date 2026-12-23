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
    stickies: [],
    lastStickiesUpdated: '',
    calMonth: null,
    // 手机端底部导航当前页：notes / dates / stickies
    mtab: 'notes',
    // 自定义撤销栈：contenteditable 的原生 undo 会被 renumberEditor/自动链接的 DOM 改写破坏
    undoStack: [],
    undoPos: -1,
    undoTimer: null,
    applyingUndo: false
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
  function isDark() {
    var m = state.settings ? state.settings.theme : 'light';
    if (m === 'system') return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
    return m === 'dark';
  }
  function rules() { return state.settings ? state.settings.rules : AN.DEFAULT_RULES(); }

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
      var isActive = !state.currentStickyId && key === state.current;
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
    if ($('stickyCount')) $('stickyCount').textContent = state.stickies.length;
    state.stickies.forEach(function (st) {
      var item = document.createElement('div');
      item.className = 'sticky-item' + (st.id === state.currentStickyId ? ' active' : '');
      var name = document.createElement('span');
      name.textContent = '📌 ' + st.name;
      var ops = document.createElement('span');
      ops.className = 'st-ops';
      var rn = document.createElement('span'); rn.textContent = '✎'; rn.title = '重命名';
      var del = document.createElement('span'); del.textContent = '✕'; del.title = '删除';
      rn.addEventListener('click', function (e) { e.stopPropagation(); renameSticky(st); });
      del.addEventListener('click', function (e) { e.stopPropagation(); deleteSticky(st); });
      ops.appendChild(rn); ops.appendChild(del);
      item.appendChild(name); item.appendChild(ops);
      item.addEventListener('click', function () { openSticky(st.id); });
      list.appendChild(item);
    });
  }

  function openSticky(id) {
    if (state.dirty) saveNow();
    var st = null;
    state.stickies.forEach(function (x) { if (x.id === id) st = x; });
    if (!st) return;
    state.currentStickyId = id;
    setEditorHtml(st.html || '');
    $('curDate').textContent = '📌 ' + st.name;
    state.dirty = false;
    state.lastUpdated = st.updated || '';
    resetUndoStack(); updateCounts(); setSaveState('已保存');
    renderStickyList(); renderDates();
    // 打开便签后在编辑区查看，但底部导航仍停留在「便签」页
    if (isNarrow()) { haptic(8); setMobileTab('sticky-edit'); }
  }

  function newSticky() {
    var name = prompt('便签名称：', '未命名便签');
    if (name === null) return;
    name = name.trim() || '未命名便签';
    var st = {
      id: 'st_' + Date.now() + '_' + Math.random().toString(36).slice(2, 8),
      name: name, html: '', text: '', updated: new Date().toISOString().slice(0, 19)
    };
    state.stickies.push(st);
    post('/api/stickies', { stickies: state.stickies, updated: new Date().toISOString().slice(0, 19) }).then(function (r) {
      if (r && r.updated) state.lastStickiesUpdated = r.updated;
      openSticky(st.id);
    });
  }

  function renameSticky(st) {
    var name = prompt('重命名便签：', st.name);
    if (name === null) return;
    st.name = name.trim() || st.name;
    st.updated = new Date().toISOString().slice(0, 19);
    post('/api/stickies', { stickies: state.stickies, updated: new Date().toISOString().slice(0, 19) }).then(function (r) {
      if (r && r.updated) state.lastStickiesUpdated = r.updated;
      renderStickyList();
      if (st.id === state.currentStickyId) $('curDate').textContent = '📌 ' + st.name;
    });
  }

  function deleteSticky(st) {
    if (!confirm('确定删除便签「' + st.name + '」吗？此操作不可撤销。')) return;
    state.stickies = state.stickies.filter(function (x) { return x.id !== st.id; });
    post('/api/stickies', { stickies: state.stickies, updated: new Date().toISOString().slice(0, 19) }).then(function (r) {
      if (r && r.updated) state.lastStickiesUpdated = r.updated;
      if (st.id === state.currentStickyId) { state.currentStickyId = null; switchDate(todayStr()); }
      renderStickyList();
    });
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

  function switchDate(date) {
    if (state.dirty) saveNow();
    state.currentStickyId = null;   // 切回按日期模式
    state.current = date;
    $('curDate').textContent = date + (date === todayStr() ? '（今天）' : '');
    renderDates();
    api('/api/note?date=' + encodeURIComponent(date)).then(function (r) {
      setEditorHtml(r.html || '');
      state.dirty = false;
      state.lastUpdated = r.updated || '';
      resetUndoStack();
      updateCounts();
      setSaveState('已保存');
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

    if (state.dirty || state.composing || state.applyingRemote) return;
    // 便签文件始终轮询：即使当前在日期模式，Windows 新建/修改便签也要立刻显示
    api('/api/stickies').then(function (r) {
      var remote = r.updated || '';
      if (remote && remote !== state.lastStickiesUpdated) {
        state.stickies = r.stickies || [];
        state.lastStickiesUpdated = remote;
        renderStickyList();
        if (state.currentStickyId) {
          var cur = null;
          state.stickies.forEach(function (x) { if (x.id === state.currentStickyId) cur = x; });
          if (cur) {
            var caret = getCaretGlobalOffset();
            state.applyingRemote = true;
            setEditorHtml(cur.html || '');
            $('curDate').textContent = '📌 ' + cur.name;
            state.lastUpdated = cur.updated || '';
            state.dirty = false;
            resetUndoStack(); updateCounts(); setSaveState('已保存');
            if (caret >= 0) setCaretGlobalOffset(caret);
            state.applyingRemote = false;
          } else {
            state.currentStickyId = null;
            switchDate(todayStr());
            if (isNarrow()) applyMobileTab('notes');
          }
        }
      }
    }).catch(function () { });

    if (state.currentStickyId || !state.current) return;
    api('/api/note?date=' + encodeURIComponent(state.current)).then(function (r) {
      if (!state.current || state.dirty || state.composing || state.applyingRemote) return;
      var remote = r.updated || '';
      if (!remote || remote === state.lastUpdated) return;
      // 对端改了：整篇重载并恢复光标，避免打断用户（此时本地无未保存内容）。
      var caret = getCaretGlobalOffset();
      state.applyingRemote = true;
      setEditorHtml(r.html || '');
      state.lastUpdated = remote;
      state.dirty = false;
      resetUndoStack();
      updateCounts();
      setSaveState('已保存');
      if (caret >= 0) setCaretGlobalOffset(caret);
      state.applyingRemote = false;
      toast('已同步 Windows 端的修改');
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
    state.undoStack = [$('editor').innerHTML];
    state.undoPos = 0;
    clearTimeout(state.undoTimer);
    updateUndoButtons();
  }
  function commitUndoSnapshot() {
    if (state.applyingUndo || state.applyingRemote) return;
    var html = $('editor').innerHTML;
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
  function scheduleSave() {
    state.dirty = true;
    setSaveState('保存中…');
    clearTimeout(state.saveTimer);
    state.saveTimer = setTimeout(saveNow, 800);
  }
  function saveNow() {
    if (!state.dirty) return;
    clearTimeout(state.saveTimer);
    var editor = $('editor');
    // 只读取当前 DOM 保存，绝不重写 innerHTML —— 重写会重置光标，
    // 导致「输入 1. 变成 .1」和「回车后光标往上蹦」。编号在回车/删除时已排好。
    var html = editor.innerHTML;
    var text = editorPlainText();

    // 便签模式：把编辑区内容写回对应便签
    if (state.currentStickyId) {
      var st = null;
      state.stickies.forEach(function (x) { if (x.id === state.currentStickyId) st = x; });
      if (!st) { state.dirty = false; return; }
      st.html = html; st.text = text;
      st.updated = new Date().toISOString().slice(0, 19);
      post('/api/stickies', { stickies: state.stickies, updated: new Date().toISOString().slice(0, 19) }).then(function (r) {
        state.dirty = false;
        setSaveState('已保存');
        if (r && r.updated) state.lastStickiesUpdated = r.updated;
        renderStickyList();
      }).catch(function () { setSaveState('保存失败'); toast('保存失败，请稍后重试'); });
      return;
    }

    if (!state.current) return;
    post('/api/note', { date: state.current, html: html, text: text }).then(function (r) {
      state.dirty = false;
      setSaveState('已保存');
      // 服务端回传刚写入的 updated，避免轮询把"自己的保存"当成对端改动。
      if (r && r.updated) state.lastUpdated = r.updated;
      loadDates().then(renderDates);
    }).catch(function () {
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
  function getEditorTextLength() { return editorPlainText().length; }

  function handleEnter(e) {
    if (e.ctrlKey || e.shiftKey || e.altKey) return;
    // 输入法合成期间不处理（keyCode 229 / isComposing 是浏览器标准标志）。
    // 收到非合成 keydown 时顺手清掉可能卡住的标志，避免中文上屏后回车失效。
    if (e.isComposing || e.keyCode === 229) return;
    state.composing = false;

    var editor = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return;
    var range = sel.getRangeAt(0);
    if (!editor.contains(range.startContainer)) return;

    // 光标所在"行" = editor 的直接子节点。它可能是 <p>/<div>，也可能是
    // 刚输入、尚未被浏览器包成块的一段裸文本节点。旧版只认 <p>/<div>，
    // 导致第一行（裸文本）回车时直接 return，编号不生效 —— 这是主要 bug。
    var block = range.startContainer;
    while (block && block.parentNode !== editor) block = block.parentNode;
    if (!block) return;

    // 含图片的行：用户约定「编号后带图片再回车 = 退出编号，不生成新行」（两端一致）。
    // 只清除当前行的编号前缀、保留图片，绝不插入新段落，也绝不重建原块（会丢 <img>）。
    var hasImg = (block.nodeType === 1 && block.querySelector('img'));
    if (hasImg) {
      var rtext = blockText(block);
      var rlen = AN.leadingNumberLength(rtext, rules());
      if (rlen > 0) {
        // 只删段首编号对应的纯文本字符，图片原样保留
        removeLeadingChars(block, rlen);
        var rcaret = getCaretGlobalOffset();
        renumberEditor();
        setCaretGlobalOffset(Math.max(0, Math.min(rcaret - rlen, getEditorTextLength())));
      }
      scheduleUndoCommit();
      scheduleSave(); updateCounts();
      e.preventDefault();
      return;
    }

    // 其他富内容行（加粗/链接/下划线/字体样式）：绝不重建原块（replaceChild 会丢格式/链接）。
    // 只在原块之后插入一个新段落，编号按块文本判断，原块原样保留。
    var rich = (block.nodeType === 1 && block.querySelector('a, b, strong, i, em, span, font, u'));
    if (rich) {
      var rtext2 = blockText(block);
      var rnext = AN.nextPrefix(rtext2, rules());
      // 空编号行（含富样式）回车：清除编号、退出列表，不插入新行。
      // 旧实现无论 exitList 都用空前缀插入新行，导致「编号后无文本回车不清编号、直接换行」。
      if (rnext && rnext.exitList) {
        var rlen = AN.leadingNumberLength(rtext2, rules());
        if (rlen > 0) removeLeadingChars(block, rlen);
        var rcaret2 = getCaretGlobalOffset();
        renumberEditor();
        setCaretGlobalOffset(Math.max(0, rcaret2 - rlen));
        scheduleUndoCommit();
        scheduleSave(); updateCounts();
        e.preventDefault();
        return;
      }
      // 行首回车：在上方新增一行（只放编号前缀），原富内容行及后续编号顺延，原块格式不动。
      if (caretOffsetIn(block) === 0 && rnext && !rnext.exitList) {
        var rlen2 = AN.leadingNumberLength(rtext2, rules());
        var rline = makeLine(rtext2.substring(0, rlen2));
        editor.insertBefore(rline, block);
        setCaret(rline, rlen2);
        var rc4 = getCaretGlobalOffset();
        renumberEditor();
        setCaretGlobalOffset(rc4);
        scheduleUndoCommit();
        scheduleSave(); updateCounts();
        e.preventDefault();
        return;
      }
      var rprefix = (rnext && !rnext.exitList) ? rnext.prefix : '';
      var added = makeLine(rprefix);
      editor.insertBefore(added, block.nextSibling);
      setCaret(added, rprefix.length);
      var rcaret3 = getCaretGlobalOffset();
      renumberEditor();
      setCaretGlobalOffset(rcaret3);
      scheduleUndoCommit();
      scheduleSave(); updateCounts();
      e.preventDefault();
      return;
    }

    var bare = block.nodeType === 3;
    var text = bare ? (block.nodeValue || '') : (block.innerText || '');
    var off = bare ? range.startOffset : caretOffsetIn(block);
    var before = text.substring(0, off);
    var after = text.substring(off);

    // 光标在编号行最前面（行首）回车：在上方新增一行，原行及后续编号顺延。
    // 与 Windows 端一致：「1.甲 / 2.乙」在「1.甲」行首回车 → 「1.（空）/ 2.甲 / 3.乙」。
    // 用整行 text 判断编号（行首时 before 为空，nextPrefix(before) 认不出编号行）。
    // 行中/行尾回车仍走下方插入的原有行为，不受影响。
    var whole = AN.nextPrefix(text, rules());
    if (off === 0 && whole && !whole.exitList) {
      var wlen = AN.leadingNumberLength(text, rules());
      var wline = makeLine(text.substring(0, wlen)); // 新行只放编号前缀，内容为空
      editor.insertBefore(wline, block);
      setCaret(wline, wlen);
      var wcaret = getCaretGlobalOffset();
      renumberEditor();
      setCaretGlobalOffset(wcaret);
      scheduleUndoCommit();
      scheduleSave(); updateCounts();
      e.preventDefault();
      return;
    }

    var next = AN.nextPrefix(before, rules());
    if (!next) return; // 非编号行，交给浏览器默认换行

    e.preventDefault();

    // 空编号行回车 -> 清除当前行编号，变成空行（Word 行为）。
    // 旧实现插入一个空的新行、原行编号仍留着，表现为「回车删不掉编号」。
    if (next.exitList) {
      var len = AN.leadingNumberLength(before, rules());
      var clean = makeLine(before.substring(len) + after);
      editor.replaceChild(clean, block);
      setCaret(clean, 0);
    } else {
      // 当前行只保留光标前内容；光标后的内容移到新行并加上编号。
      var line1 = makeLine(before);
      var line2 = makeLine(next.prefix + after);
      editor.replaceChild(line1, block);
      editor.insertBefore(line2, line1.nextSibling);
      setCaret(line2, next.prefix.length);
    }

    // 全文重排（保持连续编号），并保持光标相对位置不跳动
    var caret = getCaretGlobalOffset();
    renumberEditor();
    setCaretGlobalOffset(caret);
    scheduleUndoCommit();
    scheduleSave();
    updateCounts();
  }

  function renumberEditor() {
    var editor = $('editor');
    var blocks = [];
    Array.prototype.forEach.call(editor.childNodes, function (node) {
      if (node.nodeType === 1) blocks.push(node);
    });
    var lines = blocks.map(function (b) { return b.innerText || ''; });
    var numbered = AN.renumberLines(lines, rules());
    blocks.forEach(function (b, i) {
      if (numbered[i] !== lines[i]) {
        // 含富内容（链接/图片/加粗）的行整行重写会破坏内容，跳过；
        // 纯编号行安全地只改第一个文本节点，避免整块 innerHTML 抖动。
        if (b.querySelector('a, img, b, strong, i, em')) return;
        if (b.firstChild && b.firstChild.nodeType === 3) {
          b.firstChild.nodeValue = numbered[i];
        } else {
          b.textContent = numbered[i];
        }
      }
    });
  }

  // ---------- 图片粘贴 ----------
  function handlePaste(e) {
    var items = e.clipboardData && e.clipboardData.items;
    if (!items) return;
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
          scheduleSave(); updateCounts();
        };
        reader.readAsDataURL(file);
        return;
      }
    }
    // 纯文本 URL/邮箱自动转超链接
    var text = e.clipboardData.getData('text/plain');
    if (text && /^(https?:\/\/|www\.|[\w.+-]+@[\w-]+\.[\w.]+)/i.test(text.trim())) {
      e.preventDefault();
      var a = document.createElement('a');
      var url = text.trim();
      a.href = /^https?:\/\//i.test(url) ? url : (/^www\./i.test(url) ? 'https://' + url : 'mailto:' + url);
      a.textContent = url;
      a.target = '_blank'; a.rel = 'noopener';
      insertNode(a);
      scheduleSave(); updateCounts();
    }
  }
  function insertNode(node) {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) { $('editor').appendChild(node); return; }
    var range = sel.getRangeAt(0);
    range.deleteContents();
    range.insertNode(node);
    range.setStartAfter(node); range.collapse(true);
    sel.removeAllRanges(); sel.addRange(range);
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

  function deleteNoteItem(key) {
    if (!key) return;
    confirm('确定删除「' + key + '」吗？此操作不可撤销。', function () {
      post('/api/note/delete', { key: key }).then(function () {
        return loadDates().then(function () {
          if (state.current === key) switchDate(todayStr());
          else renderDates();
          toast('已删除 ' + key);
        });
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
        navigator.clipboard.readText().then(function (t) { insertNode(document.createTextNode(t)); scheduleSave(); }).catch(function () { toast('请使用 Ctrl+V 粘贴'); });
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

  // ---------- 设置 ----------
  function loadDataDir() {
    api('/api/data-dir').then(function (d) {
      $('curDataDir').textContent = d.current || '默认目录';
      $('curDataDir').title = d.current || '';
      $('dataDirInput').value = d.path || '';
      var sel = $('dirSelect');
      sel.innerHTML = '<option value="">（默认目录）</option>';
      (d.dirs || []).forEach(function (dir) {
        var opt = document.createElement('option');
        opt.value = dir; opt.textContent = dir;
        if (dir === d.current) opt.selected = true;
        sel.appendChild(opt);
      });
    });
  }
  function openSettings() {
    renderRules();
    loadDataDir();
    applyTheme();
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
      panel.classList.remove('closing');
      state.settingsCloseTimer = null;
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
      if (showToast !== false) toast('已切换数据目录');
      loadDataDir();
      state.dates = [];
      // 切换目录后必须重绘日期列表，否则左侧还显示旧目录的记录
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
    state.settings.paper_color = $('paperColor').value;
    state.settings.default_font = $('defaultFont') ? $('defaultFont').value : '';
    // 数据目录也随「保存设置」一起提交：用户改了路径后习惯点底部的保存按钮，
    // 之前只保存主题/规则不提交目录，导致选了路径却不生效。
    var dirP = $('dataDirInput').value.trim();
    post('/api/settings', state.settings).then(function () {
      if (dirP !== (state.settings.data_dir || '')) {
        return applyDataDir(false);
      }
    }).then(function () {
      applyTheme();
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
      if (isNarrow()) {
        if (!document.body.getAttribute('data-mtab')) document.body.setAttribute('data-mtab', state.mtab || 'notes');
        setTimeout(function () { positionNavIndicator(); }, 80);
      } else {
        document.body.removeAttribute('data-mtab');
      }
    };
    if (narrowQuery && narrowQuery.addEventListener) narrowQuery.addEventListener('change', onResize);
    else if (narrowQuery && narrowQuery.addListener) narrowQuery.addListener(onResize);
    else window.addEventListener('resize', onResize);
  }

  // ---------- 手机端底部悬浮玻璃导航 ----------
  var mnavSettingsOpen = false;
  var lastNavKey = null;
  // 触觉反馈：Android / Chrome 与部分 WebView 支持 navigator.vibrate；iOS Safari 无此 API 时静默忽略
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
    if (tab !== 'notes' && tab !== 'stickies' && tab !== 'sticky-edit' && tab !== 'dates') tab = 'notes';
    if (tab === 'sticky-edit' && !state.currentStickyId) tab = 'stickies';
    // 从便签编辑回到「速记」：恢复按日期显示当前笔记，不能继续显示便签内容
    if (tab === 'notes' && state.currentStickyId && !opts.keepSticky) {
      switchDate(state.current || todayStr());
    }
    state.mtab = tab;
    document.body.setAttribute('data-mtab', tab);
    if (tab !== 'notes') hideContextMenu();
    if (tab === 'stickies') renderStickyList();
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
    if (backStickies) backStickies.addEventListener('click', function () { haptic(8); setMobileTab('stickies'); });
    var backDates = $('datesBackBtn');
    if (backDates) backDates.addEventListener('click', function () { haptic(8); setMobileTab('notes'); });
    positionNavIndicator(state.mtab || 'notes');
    // 软键盘弹出时隐藏底部导航，避免悬在键盘上方
    if (window.visualViewport) {
      var onVv = function () {
        var kb = window.innerHeight - window.visualViewport.height > 140;
        document.body.classList.toggle('kb-open', isNarrow() && kb);
        if (!kb && isNarrow()) positionNavIndicator();
      };
      window.visualViewport.addEventListener('resize', onVv);
      window.addEventListener('orientationchange', function () {
        setTimeout(function () { positionNavIndicator(); }, 280);
      });
    }
    window.addEventListener('resize', function () { if (isNarrow()) positionNavIndicator(); });
  }

  // ---------- 速记笔记 / 便签分组折叠（带动画） ----------
  function setSectionCollapsed(kind, collapsed) {
    var wrap = $(kind + 'Wrap');
    var btn = $(kind + 'ToggleBtn');
    if (!wrap) return;
    wrap.classList.toggle('collapsed', !!collapsed);
    if (btn) {
      btn.textContent = collapsed ? '▸' : '▾';
      btn.title = (collapsed ? '展开' : '收起') + (kind === 'date' ? '速记笔记' : '便签');
    }
  }
  function initFolds() {
    $('dateToggleBtn').addEventListener('click', function () {
      setSectionCollapsed('date', !$('dateWrap').classList.contains('collapsed'));
    });
    $('stickyToggleBtn').addEventListener('click', function () {
      setSectionCollapsed('sticky', !$('stickyWrap').classList.contains('collapsed'));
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
      // 中文上屏后补一次重排（合成期间被跳过），同样保持光标不动
      var caret = getCaretGlobalOffset();
      renumberEditor();
      if (caret >= 0) setCaretGlobalOffset(caret);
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
      if ((e.ctrlKey || e.metaKey) && k === 'b') { e.preventDefault(); document.execCommand('bold'); scheduleUndoCommit(); syncFormatButtons(); }
      if ((e.ctrlKey || e.metaKey) && k === 'u') { e.preventDefault(); document.execCommand('underline'); scheduleUndoCommit(); syncFormatButtons(); }
      if ((e.ctrlKey || e.metaKey) && k === 's') { e.preventDefault(); saveNow(); }
    });
    editor.addEventListener('input', function () {
      if (state.applyingUndo || state.applyingRemote) return;
      // 删除行后自动递减：输入/删除时做一次全文重排，但保持光标位置不动。
      // 输入法合成期间跳过，避免打断；合成结束后由 compositionend 补一次。
      if (!state.composing) {
        var caret = getCaretGlobalOffset();
        renumberEditor();
        if (caret >= 0) setCaretGlobalOffset(caret);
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
    $('saveSettings').addEventListener('click', function () { haptic(12); saveSettings(); });
    $('applyDataDir').addEventListener('click', applyDataDir);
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
      var url = prompt('输入网址或邮箱：');
      if (!url) return;
      url = url.trim();
      var href = /^https?:\/\//i.test(url) ? url : (/^www\./i.test(url) ? 'https://' + url : (/@/.test(url) ? 'mailto:' + url : 'https://' + url));
      var a = document.createElement('a');
      a.href = href; a.textContent = url; a.target = '_blank'; a.rel = 'noopener';
      insertNode(a); scheduleSave(); updateCounts();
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
    window.addEventListener('beforeunload', function () { if (state.dirty) saveNow(); });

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
      return Promise.all([loadDates(), loadStickies()]);
    }).then(function () {
      switchDate(todayStr());
    });

    // 暴露给测试
    window.__dn = { state: state, AN: AN, saveNow: saveNow, switchDate: switchDate, doSearch: doSearch,
                    newNote: newNote, loadDates: loadDates, openSticky: openSticky,
                    toggleCalendar: toggleCalendar, setSectionCollapsed: setSectionCollapsed,
                    setMobileTab: setMobileTab, openDatesSheet: openDatesSheet, positionNavIndicator: positionNavIndicator,
                    openSettingsFromNav: openSettingsFromNav, closeSettings: closeSettings,
                    deleteNoteItem: deleteNoteItem, openMoveTime: openMoveTime, doMoveTime: doMoveTime };
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
