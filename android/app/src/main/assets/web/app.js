/* 每日速记 · 安卓版 —— 移动端交互与数据层 */
(function () {
  'use strict';

  var AN = window.AutoNumber;
  var $ = function (id) { return document.getElementById(id); };
  var KEY_HX = 'DailyNote.HX.2026.hxnote.v1';
  var MAGIC = 'HXNOTE1';
  var VERSION = '1.0.8.7';

  /* ---------- 原生桥接（浏览器预览时自动降级） ---------- */
  var BR = window.DnBridge || {
    getInsets: function () { return JSON.stringify({ top: 0, bottom: 0 }); },
    setGlass: function () {}, setDark: function () {}, setTransparentNav: function () {}, setAppIcon: function () {}, toast: function (m) { showToast(m); },
    getPref: function (k) { try { return localStorage.getItem('dn_' + k) || ''; } catch (e) { return ''; } },
    setPref: function (k, v) { try { localStorage.setItem('dn_' + k, v); } catch (e) {} },
    apiRequest: null, pickFile: null, saveFile: null
  };
  var apiSeq = 0;
  var apiCbs = {};
  window.__dnApiCb = function (id, ok, text) {
    var cb = apiCbs[id];
    if (!cb) return;
    delete apiCbs[id];
    cb(ok, text);
  };
  function pref(k, def) {
    var v = BR.getPref(k);
    if (v === null || v === undefined || v === '') return def;
    return v;
  }
  function setPref(k, v) { BR.setPref(k, String(v)); }

  /* ---------- 设置 ---------- */
  var DEFAULTS = {
    glass: 'ios', nav: 'auto', icon: 'light', blur: 24, alpha: 62, radius: 22, gloss: 70, ambient: true,
    theme: 'auto', accent: 'azure', fontSize: 16,
    nasUrl: '', rules: AN.DEFAULT_RULES(), defaultFont: ''
  };
  function loadSettings() {
    var s = {};
    for (var k in DEFAULTS) s[k] = DEFAULTS[k];
    try {
      var raw = pref('settings', '');
      if (raw) {
        var obj = JSON.parse(raw);
        for (var k2 in obj) if (Object.prototype.hasOwnProperty.call(s, k2)) s[k2] = obj[k2];
      }
    } catch (e) {}
    return s;
  }
  var S = loadSettings();
  var lastNativeIcon = '';
  function saveSettings() { setPref('settings', JSON.stringify(S)); }

  function isDark() {
    if (S.theme === 'dark') return true;
    if (S.theme === 'light') return false;
    return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
  }

  function applySettings() {
    var dark = isDark();
    document.body.setAttribute('data-theme', dark ? 'dark' : 'light');
    document.body.setAttribute('data-glass', S.glass);
    var navMode = S.nav === 'auto' ? (S.glass === 'mi' ? 'mi' : 'ios') : S.nav;
    document.body.setAttribute('data-nav', navMode);
    var iconMode = S.icon === 'auto' ? (dark ? 'dark' : 'light') : S.icon;
    document.body.setAttribute('data-icon', iconMode);
    var iconSrc = iconMode === 'dark' ? 'icon_dark.png' : 'icon_light.png';
    document.querySelectorAll('.brand-icon,#aboutLogo').forEach(function (img) { img.src = iconSrc; });
    document.body.setAttribute('data-accent', S.accent);
    document.body.classList.toggle('no-ambient', !S.ambient);
    var root = document.documentElement.style;
    root.setProperty('--blur', S.blur + 'px');
    root.setProperty('--alpha', (S.alpha / 100).toFixed(2));
    root.setProperty('--radius', S.radius + 'px');
    root.setProperty('--gloss', (S.gloss / 100).toFixed(2));
    root.setProperty('--font-size', S.fontSize + 'px');
    if (S.defaultFont) root.setProperty('--editor-font', S.defaultFont);
    else root.removeProperty('--editor-font');
    var meta = document.querySelector('meta[name="theme-color"]');
    if (meta) meta.setAttribute('content', dark ? '#09111f' : '#eef3fb');
    try {
      BR.setGlass(S.glass, S.blur, S.alpha);
      BR.setDark(dark);
      BR.setTransparentNav(navMode === 'mi');
      if (iconMode !== lastNativeIcon) { BR.setAppIcon(iconMode); lastNativeIcon = iconMode; }
    } catch (e) {}
    syncSettingsUI();
  }

  function syncSettingsUI() {
    document.querySelectorAll('#glassModes .mode-card').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-mode') === S.glass);
    });
    document.querySelectorAll('#navSeg button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-val') === S.nav);
    });
    document.querySelectorAll('#iconSeg button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-val') === S.icon);
    });
    $('rngBlur').value = S.blur; $('valBlur').textContent = S.blur + 'px';
    $('rngAlpha').value = S.alpha; $('valAlpha').textContent = S.alpha + '%';
    $('rngRadius').value = S.radius; $('valRadius').textContent = S.radius + 'px';
    $('rngGloss').value = S.gloss; $('valGloss').textContent = S.gloss + '%';
    $('swAmbient').checked = !!S.ambient;
    document.querySelectorAll('#themeSeg button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-val') === S.theme);
    });
    document.querySelectorAll('#accentDots button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-val') === S.accent);
    });
    document.querySelectorAll('#fontSizeSeg button').forEach(function (b) {
      b.classList.toggle('active', Number(b.getAttribute('data-val')) === Number(S.fontSize));
    });
    $('nasUrl').value = S.nasUrl || '';
  }

  /* ---------- 安全区（含小米手势小白条） ---------- */
  function applyInsets(ins) {
    var top = Math.max(0, Number(ins && ins.top) || 0);
    var bottom = Math.max(0, Number(ins && ins.bottom) || 0);
    document.documentElement.style.setProperty('--status-top', top + 'px');
    // 原生传入的是 navigationBars inset（小米小白条所在区域），额外留 8px 呼吸空间
    document.documentElement.style.setProperty('--nav-bottom', (bottom > 0 ? bottom + 8 : 0) + 'px');
  }
  window.__dnInsets = function (json) {
    try { applyInsets(typeof json === 'string' ? JSON.parse(json) : json); } catch (e) {}
  };
  try { applyInsets(JSON.parse(BR.getInsets())); } catch (e) {}

  /* ---------- 数据源：飞牛 NAS 或本地离线 ---------- */
  var state = {
    tab: 'notes', keys: [], key: '', note: null, stickies: [],
    dirty: false, saveTimer: null, undoStack: [], undoIdx: -1, lastUndoCommit: 0,
    calY: new Date().getFullYear(), calM: new Date().getMonth() + 1,
    editingStickyId: '', moveMode: false, syncing: false
  };
  function isRemote() { return !!(S.nasUrl && S.nasUrl.trim()); }
  function apiBase() { return S.nasUrl.replace(/\/+$/, ''); }

  function api(path, method, body) {
    method = method || 'GET';
    var payload = body ? JSON.stringify(body) : '';
    if (BR.apiRequest) {
      return new Promise(function (resolve, reject) {
        var id = 'cb' + (++apiSeq);
        apiCbs[id] = function (ok, text) {
          if (!ok) { reject(new Error(text || '请求失败')); return; }
          try { resolve(JSON.parse(text)); } catch (e) { resolve({}); }
        };
        BR.apiRequest(method, apiBase() + path, payload, id);
      });
    }
    return new Promise(function (resolve, reject) {
      var xhr = new XMLHttpRequest();
      xhr.open(method, apiBase() + path, true);
      xhr.timeout = 6000;
      if (body) { xhr.setRequestHeader('Content-Type', 'application/json'); }
      xhr.onload = function () {
        if (xhr.status >= 200 && xhr.status < 300) {
          try { resolve(JSON.parse(xhr.responseText)); } catch (e) { resolve({}); }
        } else reject(new Error('HTTP ' + xhr.status));
      };
      xhr.onerror = function () { reject(new Error('无法连接服务器')); };
      xhr.ontimeout = function () { reject(new Error('连接超时')); };
      xhr.send(body ? JSON.stringify(body) : null);
    });
  }

  function localGet(k, def) {
    try { var v = localStorage.getItem(k); return v ? JSON.parse(v) : def; } catch (e) { return def; }
  }
  function localSet(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch (e) {} }
  function localNotes() { return localGet('dn_local_notes', {}); }
  function localStickies() { return localGet('dn_local_stickies', []); }

  function setSyncState(status, title, desc) {
    var dot = $('syncDot');
    dot.className = 'dot-state' + (status === 'on' ? ' on' : status === 'err' ? ' err' : '');
    $('syncModeTitle').textContent = title;
    $('syncModeDesc').textContent = desc;
    var badge = $('saveBadge');
    if (status === 'on') { badge.textContent = '已同步'; badge.className = 'save-badge'; }
    else if (status === 'err') { badge.textContent = '离线'; badge.className = 'save-badge offline'; }
    else { badge.textContent = '本地已保存'; badge.className = 'save-badge'; }
  }
  function refreshSyncLabel() {
    if (isRemote()) setSyncState('on', '飞牛同步', apiBase());
    else setSyncState('', '本地模式', '数据保存在手机本地，可连接飞牛同步');
  }

  function todayStr() {
    var d = new Date();
    return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
  }
  function sortKeys(keys) {
    return keys.slice().sort(function (a, b) {
      var ma = /^(\d{4}-\d{2}-\d{2})(?:-(\d+))?$/.exec(a) || [];
      var mb = /^(\d{4}-\d{2}-\d{2})(?:-(\d+))?$/.exec(b) || [];
      var x = (ma[1] || a) + '-' + String(Number(ma[2] || 1)).padStart(4, '0');
      var y = (mb[1] || b) + '-' + String(Number(mb[2] || 1)).padStart(4, '0');
      return x < y ? 1 : x > y ? -1 : 0;
    });
  }
  function niceDate(key) {
    var m = /^(\d{4})-(\d{2})-(\d{2})(?:-(\d+))?$/.exec(key || '');
    if (!m) return key || '—';
    var w = ['周日', '周一', '周二', '周三', '周四', '周五', '周六'];
    var d = new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3]));
    return m[1] + '年' + Number(m[2]) + '月' + Number(m[3]) + '日 ' + w[d.getDay()] + (m[4] ? ' · ' + m[4] : '');
  }
  function shortDate(key) {
    var m = /^(\d{4})-(\d{2})-(\d{2})(?:-(\d+))?$/.exec(key || '');
    if (!m) return key || '';
    return Number(m[2]) + '/' + Number(m[3]) + (m[4] ? '-' + m[4] : '');
  }
  function htmlToText(html) {
    var div = document.createElement('div');
    div.innerHTML = html || '';
    div.querySelectorAll('br').forEach(function (b) { b.parentNode.replaceChild(document.createTextNode('\n'), b); });
    div.querySelectorAll('p,div').forEach(function (p) { p.appendChild(document.createTextNode('\n')); });
    return (div.innerText || div.textContent || '').replace(/\n{3,}/g, '\n\n').trim();
  }
  function editorPlainText() {
    var ed = $('editor');
    var lines = [];
    Array.prototype.forEach.call(ed.childNodes, function (n) {
      if (n.nodeType === 1) lines.push((n.innerText || n.textContent || '').replace(/\u00a0/g, ' '));
      else if (n.nodeType === 3) lines.push(n.nodeValue);
    });
    return lines.join('\n').replace(/\s+$/, '');
  }

  function loadKeys() {
    if (isRemote()) {
      return api('/api/dates').then(function (d) {
        state.keys = sortKeys(d.keys && d.keys.length ? d.keys : (d.dates || []));
        return state.keys;
      }).catch(function (e) {
        setSyncState('err', '同步失败', e.message);
        state.keys = sortKeys(Object.keys(localNotes()));
        return state.keys;
      });
    }
    state.keys = sortKeys(Object.keys(localNotes()));
    return Promise.resolve(state.keys);
  }

  function loadStickies() {
    if (isRemote()) {
      return api('/api/stickies').then(function (d) {
        state.stickies = (d && d.stickies) || [];
        return state.stickies;
      }).catch(function () { state.stickies = localStickies(); return state.stickies; });
    }
    state.stickies = localStickies();
    return Promise.resolve(state.stickies);
  }

  function saveStickies() {
    if (isRemote()) {
      return api('/api/stickies', 'POST', { stickies: state.stickies }).catch(function () {});
    }
    localSet('dn_local_stickies', state.stickies);
    return Promise.resolve();
  }

  /* ---------- 渲染 ---------- */
  function renderDateStrip() {
    var box = $('dateStrip');
    box.innerHTML = '';
    var list = state.keys.slice(0, 14);
    if (!list.length) list = [todayStr()];
    list.forEach(function (k) {
      var b = document.createElement('button');
      b.className = 'date-chip' + (k === state.key ? ' active' : '');
      b.textContent = shortDate(k);
      b.onclick = function () { openNote(k); };
      box.appendChild(b);
    });
    var add = document.createElement('button');
    add.className = 'date-chip';
    add.textContent = '＋ 新建';
    add.onclick = function () { newNoteToday(); };
    box.appendChild(add);
  }

  function renderStickies() {
    var grid = $('stickyGrid');
    grid.innerHTML = '';
    $('stickySub').textContent = state.stickies.length + ' 张便签';
    if (!state.stickies.length) {
      grid.innerHTML = '<div class="sticky-empty">还没有便签<br>点击右上角 ＋ 新建一张</div>';
      return;
    }
    state.stickies.slice().sort(function (a, b) { return (b.updated || '') > (a.updated || '') ? 1 : -1; }).forEach(function (s) {
      var btn = document.createElement('button');
      btn.className = 'sticky-card glass';
      var t = document.createElement('div'); t.className = 'sc-title'; t.textContent = s.name || '未命名便签';
      var x = document.createElement('div'); x.className = 'sc-text'; x.textContent = stripHtml(s.html || s.text || '');
      var tm = document.createElement('div'); tm.className = 'sc-time'; tm.textContent = (s.updated || '').slice(0, 16).replace('T', ' ');
      btn.appendChild(t); btn.appendChild(x); btn.appendChild(tm);
      btn.onclick = function () { openSticky(s.id); };
      grid.appendChild(btn);
    });
  }
  function stripHtml(h) {
    var d = document.createElement('div'); d.innerHTML = h || '';
    return (d.innerText || d.textContent || '').replace(/\s+/g, ' ').trim();
  }

  function updateCounts() {
    var text = editorPlainText();
    $('wordCount').textContent = text.length + ' 字';
  }
  function setSaveBadge(txt, cls) {
    var b = $('saveBadge'); b.textContent = txt; b.className = 'save-badge' + (cls ? ' ' + cls : '');
  }

  /* ---------- 笔记读写 ---------- */
  function openNote(key) {
    if (state.dirty) saveNow();
    state.key = key;
    $('curDateLabel').textContent = niceDate(key);
    $('headSub').textContent = '记录此刻 · ' + shortDate(key);
    renderDateStrip();
    var p;
    if (isRemote()) {
      p = api('/api/note?date=' + encodeURIComponent(key)).catch(function (e) {
        setSyncState('err', '同步失败', e.message);
        var local = localNotes()[key];
        return local || { html: '', text: '' };
      });
    } else {
      p = Promise.resolve(localNotes()[key] || { html: '', text: '' });
    }
    return p.then(function (d) {
      state.note = d || { html: '', text: '' };
      $('editor').innerHTML = state.note.html || '';
      resetUndoStack();
      updateCounts();
      updateFormatButtons();
    });
  }

  function newNoteToday() {
    var base = todayStr();
    if (isRemote()) {
      api('/api/newnote?date=' + base).then(function (d) {
        loadKeys().then(function () { openNote(d.key); });
      }).catch(function (e) {
        showToast('新建失败：' + e.message);
      });
    } else {
      var notes = localNotes();
      var n = 1;
      while (notes[base + '-' + n]) n++;
      var key = notes[base] ? base + '-' + n : base;
      notes[key] = { html: '', text: '', updated: new Date().toISOString() };
      localSet('dn_local_notes', notes);
      loadKeys().then(function () { openNote(key); });
    }
  }

  function scheduleSave() {
    state.dirty = true;
    setSaveBadge('保存中…', 'saving');
    clearTimeout(state.saveTimer);
    state.saveTimer = setTimeout(saveNow, 700);
  }

  function saveNow() {
    clearTimeout(state.saveTimer);
    if (!state.key) return Promise.resolve();
    var ed = $('editor');
    var html = ed.innerHTML;
    var text = editorPlainText();
    state.dirty = false;
    var obj = { date: state.key, html: html, text: text };
    if (isRemote()) {
      return api('/api/note', 'POST', obj).then(function () {
        if (refreshSyncLabel) setSyncState('on', '飞牛同步', apiBase());
      }).catch(function (e) {
        // 远程不可用时把内容暂存本地，避免丢笔记
        var notes = localNotes(); notes[state.key] = obj; localSet('dn_local_notes', notes);
        setSyncState('err', '暂未同步', e.message + '（已存本地）');
      });
    }
    var notes = localNotes();
    notes[state.key] = { html: html, text: text, updated: new Date().toISOString() };
    localSet('dn_local_notes', notes);
    setSaveBadge('本地已保存');
    loadKeys().then(renderDateStrip);
    return Promise.resolve();
  }

  /* ---------- 自动编号与回车（移植自飞牛端已验证逻辑） ---------- */
  function rules() { return S.rules || AN.DEFAULT_RULES(); }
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
  function caretOffsetIn(block) {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount || !block) return 0;
    var range = sel.getRangeAt(0);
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
    } else if (el.childNodes.length === 0) {
      range.selectNodeContents(el); range.collapse(true);
    } else {
      var walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT, null, false);
      var node, remaining = offset, placed = false;
      while ((node = walker.nextNode())) {
        var len = node.nodeValue.length;
        if (remaining <= len) { range.setStart(node, remaining); range.collapse(true); placed = true; break; }
        remaining -= len;
      }
      if (!placed) { range.selectNodeContents(el); range.collapse(false); }
    }
    sel.removeAllRanges(); sel.addRange(range);
  }
  function getCaretGlobalOffset() {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return -1;
    var r = sel.getRangeAt(0).cloneRange();
    var ed = $('editor');
    if (!ed.contains(r.startContainer)) return -1;
    var pre = r.cloneRange();
    pre.selectNodeContents(ed);
    pre.setEnd(r.startContainer, r.startOffset);
    return pre.toString().length;
  }
  function setCaretGlobalOffset(offset) {
    if (offset < 0) return;
    var ed = $('editor');
    var walker = document.createTreeWalker(ed, NodeFilter.SHOW_TEXT, null, false);
    var node, remaining = offset;
    while ((node = walker.nextNode())) {
      var len = node.nodeValue.length;
      if (remaining <= len) {
        var r = document.createRange(); r.setStart(node, remaining); r.collapse(true);
        var sel = window.getSelection(); sel.removeAllRanges(); sel.addRange(r);
        return;
      }
      remaining -= len;
    }
    var r2 = document.createRange(); r2.selectNodeContents(ed); r2.collapse(false);
    var sel2 = window.getSelection(); sel2.removeAllRanges(); sel2.addRange(r2);
  }
  function makeLine(text) {
    var p = document.createElement('p');
    if (text) p.textContent = text; else p.innerHTML = '<br>';
    return p;
  }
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
  function renumberEditor() {
    var ed = $('editor');
    var blocks = [];
    Array.prototype.forEach.call(ed.childNodes, function (n) { if (n.nodeType === 1) blocks.push(n); });
    var lines = blocks.map(function (b) { return b.innerText || ''; });
    var numbered = AN.renumberLines(lines, rules());
    blocks.forEach(function (b, i) {
      if (numbered[i] !== lines[i]) {
        if (b.querySelector('a, img, b, strong, i, em')) return;
        if (b.firstChild && b.firstChild.nodeType === 3) b.firstChild.nodeValue = numbered[i];
        else b.textContent = numbered[i];
      }
    });
  }
  function handleEnter(e) {
    if (e.ctrlKey || e.shiftKey || e.altKey) return;
    if (e.isComposing || e.keyCode === 229) { state.composing = false; return; }
    state.composing = false;
    var ed = $('editor');
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return;
    var range = sel.getRangeAt(0);
    if (!ed.contains(range.startContainer)) return;
    var block = range.startContainer;
    while (block && block.parentNode !== ed) block = block.parentNode;
    if (!block) return;

    var hasImg = (block.nodeType === 1 && block.querySelector('img'));
    if (hasImg) {
      var rtext = blockText(block);
      var rlen = AN.leadingNumberLength(rtext, rules());
      if (rlen > 0) {
        removeLeadingChars(block, rlen);
        var rcaret = getCaretGlobalOffset();
        renumberEditor();
        setCaretGlobalOffset(Math.max(0, Math.min(rcaret - rlen, editorPlainText().length)));
      }
      scheduleUndoCommit(); scheduleSave(); updateCounts(); e.preventDefault(); return;
    }
    var rich = (block.nodeType === 1 && block.querySelector('a, b, strong, i, em, span, font, u'));
    if (rich) {
      var rtext2 = blockText(block);
      var rnext = AN.nextPrefix(rtext2, rules());
      if (rnext && rnext.exitList) {
        var rlen2 = AN.leadingNumberLength(rtext2, rules());
        if (rlen2 > 0) removeLeadingChars(block, rlen2);
        var rcaret2 = getCaretGlobalOffset();
        renumberEditor(); setCaretGlobalOffset(Math.max(0, rcaret2 - rlen2));
        scheduleUndoCommit(); scheduleSave(); updateCounts(); e.preventDefault(); return;
      }
      if (caretOffsetIn(block) === 0 && rnext && !rnext.exitList) {
        var rlen3 = AN.leadingNumberLength(rtext2, rules());
        var rline = makeLine(rtext2.substring(0, rlen3));
        ed.insertBefore(rline, block);
        setCaret(rline, rlen3);
        var rc4 = getCaretGlobalOffset();
        renumberEditor(); setCaretGlobalOffset(rc4);
        scheduleUndoCommit(); scheduleSave(); updateCounts(); e.preventDefault(); return;
      }
      var rprefix = (rnext && !rnext.exitList) ? rnext.prefix : '';
      var added = makeLine(rprefix);
      ed.insertBefore(added, block.nextSibling);
      setCaret(added, rprefix.length);
      var rcaret3 = getCaretGlobalOffset();
      renumberEditor(); setCaretGlobalOffset(rcaret3);
      scheduleUndoCommit(); scheduleSave(); updateCounts(); e.preventDefault(); return;
    }

    var bare = block.nodeType === 3;
    var text = bare ? (block.nodeValue || '') : (block.innerText || '');
    var off = bare ? range.startOffset : caretOffsetIn(block);
    var before = text.substring(0, off);
    var after = text.substring(off);
    var whole = AN.nextPrefix(text, rules());
    if (off === 0 && whole && !whole.exitList) {
      var wlen = AN.leadingNumberLength(text, rules());
      var wline = makeLine(text.substring(0, wlen));
      ed.insertBefore(wline, block);
      setCaret(wline, wlen);
      var wcaret = getCaretGlobalOffset();
      renumberEditor(); setCaretGlobalOffset(wcaret);
      scheduleUndoCommit(); scheduleSave(); updateCounts(); e.preventDefault(); return;
    }
    var next = AN.nextPrefix(before, rules());
    if (!next) return;
    e.preventDefault();
    if (next.exitList) {
      var len = AN.leadingNumberLength(before, rules());
      var clean = makeLine(before.substring(len) + after);
      ed.replaceChild(clean, block);
      setCaret(clean, 0);
    } else {
      var line1 = makeLine(before);
      var line2 = makeLine(next.prefix + after);
      ed.replaceChild(line1, block);
      ed.insertBefore(line2, line1.nextSibling);
      setCaret(line2, next.prefix.length);
    }
    var caret = getCaretGlobalOffset();
    renumberEditor(); setCaretGlobalOffset(caret);
    scheduleUndoCommit(); scheduleSave(); updateCounts();
  }

  /* ---------- 撤销 / 还原 ---------- */
  function resetUndoStack() {
    state.undoStack = [$('editor').innerHTML]; state.undoIdx = 0; updateUndoButtons();
  }
  function commitUndoSnapshot() {
    var html = $('editor').innerHTML;
    if (state.undoStack[state.undoIdx] === html) return;
    state.undoStack = state.undoStack.slice(0, state.undoIdx + 1);
    state.undoStack.push(html);
    if (state.undoStack.length > 60) state.undoStack.shift();
    state.undoIdx = state.undoStack.length - 1;
    state.lastUndoCommit = Date.now();
    updateUndoButtons();
  }
  function scheduleUndoCommit() {
    clearTimeout(state.undoTimer);
    state.undoTimer = setTimeout(commitUndoSnapshot, 420);
  }
  function doUndo() {
    commitUndoSnapshot();
    if (state.undoIdx <= 0) return;
    state.undoIdx--;
    $('editor').innerHTML = state.undoStack[state.undoIdx];
    updateUndoButtons(); updateCounts(); scheduleSave();
  }
  function doRedo() {
    if (state.undoIdx >= state.undoStack.length - 1) return;
    state.undoIdx++;
    $('editor').innerHTML = state.undoStack[state.undoIdx];
    updateUndoButtons(); updateCounts(); scheduleSave();
  }
  function updateUndoButtons() {
    var u = document.querySelector('[data-act="undo"]');
    var r = document.querySelector('[data-act="redo"]');
    if (u) u.disabled = state.undoIdx <= 0;
    if (r) r.disabled = state.undoIdx >= state.undoStack.length - 1;
  }

  /* ---------- 格式工具 ---------- */
  function applyFontSizePx(px) {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount || !$('editor').contains(sel.anchorNode)) return;
    var r = sel.getRangeAt(0);
    if (r.collapsed) return;
    var span = document.createElement('span');
    span.style.fontSize = px + 'px';
    try { r.surroundContents(span); } catch (e) {
      var frag = r.extractContents(); span.appendChild(frag); r.insertNode(span);
    }
    scheduleUndoCommit(); scheduleSave();
  }
  function currentFontSize() {
    var sel = window.getSelection();
    if (!sel || !sel.anchorNode) return S.fontSize;
    var el = sel.anchorNode.nodeType === 1 ? sel.anchorNode : sel.anchorNode.parentElement;
    while (el && el !== $('editor')) {
      if (el.style && el.style.fontSize) return parseFloat(el.style.fontSize) || S.fontSize;
      el = el.parentElement;
    }
    return S.fontSize;
  }
  function execFmt(act) {
    var ed = $('editor');
    ed.focus();
    if (act === 'undo') { doUndo(); return; }
    if (act === 'redo') { doRedo(); return; }
    if (act === 'sizeUp' || act === 'sizeDown') {
      var cur = currentFontSize();
      var step = act === 'sizeUp' ? 2 : -2;
      var next = Math.max(11, Math.min(36, cur + step));
      applyFontSizePx(next);
      return;
    }
    if (act === 'link') {
      var url = window.prompt('输入链接地址', 'https://');
      if (url) document.execCommand('createLink', false, url);
    } else if (act === 'color') {
      var pop = $('colorPop');
      pop.style.display = pop.style.display === 'none' ? 'flex' : 'none';
      var sel = window.getSelection();
      if (sel && sel.rangeCount) {
        var rect = sel.getRangeAt(0).getBoundingClientRect();
        pop.style.left = Math.max(10, Math.min(window.innerWidth - 220, rect.left)) + 'px';
        pop.style.top = Math.max(10, rect.top - 50) + 'px';
      }
      return;
    } else {
      var cmd = { bold: 'bold', italic: 'italic', underline: 'underline', strike: 'strikeThrough' }[act];
      if (cmd) document.execCommand(cmd, false, null);
    }
    scheduleUndoCommit(); scheduleSave(); updateFormatButtons();
  }
  function updateFormatButtons() {
    document.querySelectorAll('.fmt-btn[data-act]').forEach(function (b) {
      var a = b.getAttribute('data-act');
      if (['bold', 'italic', 'underline', 'strike'].indexOf(a) >= 0) {
        try { b.classList.toggle('active', document.queryCommandState({ bold: 'bold', italic: 'italic', underline: 'underline', strike: 'strikeThrough' }[a])); } catch (e) {}
      }
    });
    updateUndoButtons();
  }

  /* ---------- 浮层 ---------- */
  function openSheet(id) {
    closeAllSheets();
    $(id + 'Mask').classList.add('show');
    $(id).classList.add('show');
  }
  function closeAllSheets() {
    document.querySelectorAll('.sheet-mask').forEach(function (m) { m.classList.remove('show'); });
    document.querySelectorAll('.sheet').forEach(function (s) { s.classList.remove('show'); });
    $('colorPop').style.display = 'none';
  }
  document.querySelectorAll('[data-close]').forEach(function (b) {
    b.onclick = closeAllSheets;
  });
  document.querySelectorAll('.sheet-mask').forEach(function (m) {
    m.onclick = closeAllSheets;
  });

  function showToast(msg) {
    var t = $('toast'); t.textContent = msg; t.classList.add('show');
    clearTimeout(t._timer); t._timer = setTimeout(function () { t.classList.remove('show'); }, 2200);
    try { if (BR.toast) BR.toast(msg); } catch (e) {}
  }

  /* ---------- 日历与同日篇目 ---------- */
  function renderCalendar() {
    $('calYear').value = state.calY;
    $('calMonth').value = state.calM;
    var grid = $('calGrid'); grid.innerHTML = '';
    var y = state.calY, m = state.calM;
    var first = new Date(y, m - 1, 1);
    var lead = (first.getDay() + 6) % 7;
    var days = new Date(y, m, 0).getDate();
    var exist = {};
    state.keys.forEach(function (k) { exist[k.split('-')[0] + '-' + k.split('-')[1] + '-' + k.split('-')[2]] = true; });
    var today = todayStr();
    for (var i = 0; i < lead; i++) {
      var sp = document.createElement('div'); sp.className = 'cal-cell'; grid.appendChild(sp);
    }
    for (var d = 1; d <= days; d++) {
      var ds = y + '-' + String(m).padStart(2, '0') + '-' + String(d).padStart(2, '0');
      var c = document.createElement('button');
      c.className = 'cal-cell' + (exist[ds] ? ' has' : '') + (ds === today ? ' today' : '') +
        (state.key && state.key.indexOf(ds) === 0 ? ' active' : '');
      c.textContent = d;
      c.onclick = function () {
        var dayKeys = state.keys.filter(function (k) { return k.indexOf(ds) === 0; });
        openNote(dayKeys.length ? dayKeys[0] : ds);
        closeAllSheets();
      };
      grid.appendChild(c);
    }
    var base = y + '-' + String(m).padStart(2, '0') + '-' + String(new Date().getDate()).padStart(2, '0');
    var dayKeys = state.keys.filter(function (k) { return k.indexOf(base) === 0; });
    var kb = $('calKeys'); kb.innerHTML = '';
    (dayKeys.length ? dayKeys : [base]).forEach(function (k) {
      var b = document.createElement('button');
      b.className = 'cal-key' + (k === state.key ? ' active' : '');
      b.textContent = shortDate(k) + (state.keys.indexOf(k) >= 0 ? '' : '（新建）');
      b.onclick = function () { openNote(k); closeAllSheets(); };
      kb.appendChild(b);
    });
  }
  function openDateSheet() {
    var m = /^(\d{4})-(\d{2})/.exec(state.key || todayStr());
    if (m) { state.calY = Number(m[1]); state.calM = Number(m[2]); }
    renderCalendar();
    openSheet('sheetDate');
  }

  /* ---------- 搜索 ---------- */
  function doSearch(q) {
    q = (q || '').trim();
    var box = $('searchResults');
    if (!q) { box.innerHTML = '<div class="sr-empty">输入关键词开始搜索</div>'; return; }
    if (isRemote()) {
      api('/api/search?q=' + encodeURIComponent(q)).then(function (d) {
        renderSearchResults(d.results || []);
      }).catch(function (e) { box.innerHTML = '<div class="sr-empty">搜索失败：' + e.message + '</div>'; });
    } else {
      var notes = localNotes();
      var res = [];
      Object.keys(notes).forEach(function (k) {
        var text = notes[k].text || stripHtml(notes[k].html || '');
        var idx = text.indexOf(q);
        if (idx >= 0) {
          res.push({ date: k, snippet: text.substring(Math.max(0, idx - 24), idx + 60).replace(/\s+/g, ' ') });
        }
      });
      renderSearchResults(res.sort(function (a, b) { return a.date < b.date ? 1 : -1; }));
    }
  }
  function renderSearchResults(list) {
    var box = $('searchResults');
    if (!list.length) { box.innerHTML = '<div class="sr-empty">没有找到相关内容</div>'; return; }
    box.innerHTML = '';
    list.forEach(function (it) {
      var b = document.createElement('button'); b.className = 'sr-item';
      var d = document.createElement('div'); d.className = 'sr-date'; d.textContent = niceDate(it.date);
      var s = document.createElement('div'); s.className = 'sr-snip'; s.textContent = it.snippet || '';
      b.appendChild(d); b.appendChild(s);
      b.onclick = function () { openNote(it.date); closeAllSheets(); switchTab('notes'); };
      box.appendChild(b);
    });
  }

  /* ---------- 便签 ---------- */
  function openSticky(id) {
    var s = state.stickies.filter(function (x) { return x.id === id; })[0];
    if (!s) return;
    state.editingStickyId = id;
    $('stickyTitle').value = s.name || '';
    $('stickyEditor').innerHTML = s.html || '';
    openSheet('sheetSticky');
    setTimeout(function () { $('stickyEditor').focus(); }, 260);
  }
  function saveStickyEdit() {
    var id = state.editingStickyId;
    var name = $('stickyTitle').value.trim() || '未命名便签';
    var html = $('stickyEditor').innerHTML;
    var text = ($('stickyEditor').innerText || '').trim();
    var now = new Date().toISOString().slice(0, 19);
    var s = state.stickies.filter(function (x) { return x.id === id; })[0];
    if (s) { s.name = name; s.html = html; s.text = text; s.updated = now; }
    else {
      state.stickies.push({ id: 'st_' + Date.now(), name: name, html: html, text: text, updated: now });
    }
    saveStickies().then(function () { renderStickies(); showToast('便签已保存'); });
    closeAllSheets();
  }
  function newSticky() {
    state.editingStickyId = '';
    $('stickyTitle').value = '';
    $('stickyEditor').innerHTML = '';
    openSheet('sheetSticky');
    setTimeout(function () { $('stickyTitle').focus(); }, 260);
  }

  /* ---------- 笔记菜单 ---------- */
  function deleteCurrentNote() {
    var key = state.key;
    if (!key) return;
    if (!window.confirm('确定删除「' + niceDate(key) + '」吗？删除后无法恢复。')) return;
    if (isRemote()) {
      api('/api/note/delete', 'POST', { key: key }).then(function () {
        loadKeys().then(function () { openNote(state.keys[0] || todayStr()); });
        showToast('已删除');
      }).catch(function (e) { showToast('删除失败：' + e.message); });
    } else {
      var notes = localNotes(); delete notes[key]; localSet('dn_local_notes', notes);
      loadKeys().then(function () { openNote(state.keys[0] || todayStr()); });
      showToast('已删除');
    }
    closeAllSheets();
  }
  function moveCurrentNote() {
    state.moveMode = true;
    openDateSheet();
    showToast('请点选目标日期');
  }

  /* ---------- .hx 导入导出 ---------- */
  function hxEncode(obj) {
    var raw = new TextEncoder().encode(JSON.stringify(obj));
    var enc = new Uint8Array(raw.length);
    for (var i = 0; i < raw.length; i++) enc[i] = raw[i] ^ KEY_HX.charCodeAt(i % KEY_HX.length);
    var bin = '';
    for (var j = 0; j < enc.length; j++) bin += String.fromCharCode(enc[j]);
    return MAGIC + '\n' + btoa(bin) + '\n';
  }
  function hxDecode(str) {
    var lines = String(str || '').split(/\r?\n/).map(function (x) { return x.trim(); }).filter(Boolean);
    if (lines.length < 2 || lines[0] !== MAGIC) throw new Error('不是有效的 .hx 文件');
    var bin = atob(lines.slice(1).join(''));
    var bytes = new Uint8Array(bin.length);
    for (var i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i) ^ KEY_HX.charCodeAt(i % KEY_HX.length);
    return JSON.parse(new TextDecoder().decode(bytes));
  }
  function readTextFile(file) {
    return new Promise(function (resolve, reject) {
      var r = new FileReader();
      r.onload = function () { resolve(String(r.result || '')); };
      r.onerror = function () { reject(new Error('读取失败')); };
      r.readAsText(file, 'utf-8');
    });
  }
  function pickFile() {
    if (BR.pickFile) {
      return new Promise(function (resolve, reject) {
        window.__dnPickCb = function (ok, txt) {
          if (ok) resolve(txt); else reject(new Error(txt || '读取失败'));
        };
        BR.pickFile();
      });
    }
    return new Promise(function (resolve, reject) {
      var inp = document.createElement('input');
      inp.type = 'file'; inp.accept = '.hx,text/plain';
      inp.onchange = function () {
        if (!inp.files || !inp.files[0]) { reject(new Error('未选择文件')); return; }
        readTextFile(inp.files[0]).then(resolve, reject);
      };
      inp.click();
    });
  }
  function saveTextFile(name, text) {
    if (BR.saveFile) { BR.saveFile(name, text); return; }
    var blob = new Blob([text], { type: 'text/plain;charset=utf-8' });
    var a = document.createElement('a');
    a.href = URL.createObjectURL(blob); a.download = name; a.click();
    setTimeout(function () { URL.revokeObjectURL(a.href); }, 1000);
  }
  function doExport() {
    var notes = localNotes();
    var stickies = localStickies();
    var finish = function () {
      var payload = { app: '每日速记', version: VERSION, exported: new Date().toISOString(), notes: notes, stickies: stickies };
      saveTextFile('每日速记备份_' + todayStr() + '.hx', hxEncode(payload));
      showToast('已导出 .hx 备份');
    };
    if (isRemote()) {
      Promise.all([api('/api/sync/notes').catch(function () { return null; }), api('/api/stickies').catch(function () { return null; })])
        .then(function (r) {
          if (r[0] && r[0].notes) {
            r[0].notes.forEach(function (n) { notes[n.date] = n; });
          }
          if (r[1] && r[1].stickies) stickies = r[1].stickies;
          finish();
        });
    } else finish();
  }
  function doImport() {
    pickFile().then(function (content) {
      var obj;
      try { obj = hxDecode(content); } catch (e) { showToast(e.message); return; }
      var count = 0;
      if (obj && obj.notes) {
        var notes = localNotes();
        Object.keys(obj.notes).forEach(function (k) {
          if (!/^\d{4}-\d{2}-\d{2}(?:-\d+)?$/.test(k)) return;
          notes[k] = obj.notes[k]; count++;
        });
        localSet('dn_local_notes', notes);
      } else if (obj && (obj.html || obj.text)) {
        var k = obj.date || todayStr();
        var one = localNotes(); one[k] = obj; localSet('dn_local_notes', one); count++;
      }
      if (obj && obj.stickies && obj.stickies.length) {
        var st = localStickies();
        obj.stickies.forEach(function (s) {
          if (!st.some(function (x) { return x.id === s.id; })) { st.push(s); count++; }
        });
        localSet('dn_local_stickies', st);
      }
      if (isRemote() && count) {
        var list = [];
        var nn = localNotes();
        Object.keys(nn).forEach(function (k) { list.push({ date: k, html: nn[k].html, text: nn[k].text, updated: nn[k].updated }); });
        api('/api/sync/notes', 'POST', { notes: list }).then(function () { showToast('已导入 ' + count + ' 条并同步'); refreshAll(); })
          .catch(function () { showToast('已导入 ' + count + ' 条（本地）'); refreshAll(); });
      } else {
        showToast('已导入 ' + count + ' 条');
        refreshAll();
      }
    }).catch(function (e) { if (e.message !== '未选择文件') showToast(e.message); });
  }

  /* ---------- 标签切换 ---------- */
  function switchTab(tab) {
    state.tab = tab;
    document.querySelectorAll('.page').forEach(function (p) { p.classList.toggle('active', p.id === 'page' + tab.charAt(0).toUpperCase() + tab.slice(1)); });
    document.querySelectorAll('.tab').forEach(function (b) { b.classList.toggle('active', b.getAttribute('data-tab') === tab); });
    var idx = ['notes', 'stickies', 'settings'].indexOf(tab);
    $('tabIndicator').style.transform = 'translateX(' + (idx * 100) + '%)';
    if (tab === 'stickies') loadStickies().then(renderStickies);
  }
  document.querySelectorAll('.tab').forEach(function (b) {
    b.onclick = function () { if (state.dirty) saveNow(); switchTab(b.getAttribute('data-tab')); };
  });

  /* ---------- 事件绑定 ---------- */
  function bindUI() {
    $('btnSearch').onclick = function () { $('searchInput').value = ''; doSearch(''); openSheet('sheetSearch'); setTimeout(function () { $('searchInput').focus(); }, 260); };
    $('btnCalendar').onclick = openDateSheet;
    $('btnDatePill').onclick = openDateSheet;
    $('btnNoteMenu').onclick = function () { openSheet('sheetMenu'); };
    $('btnNewSticky').onclick = newSticky;
    $('btnSaveSticky').onclick = saveStickyEdit;
    $('btnDeleteSticky').onclick = function () {
      if (!state.editingStickyId) { closeAllSheets(); return; }
      if (!window.confirm('删除这张便签？')) return;
      state.stickies = state.stickies.filter(function (x) { return x.id !== state.editingStickyId; });
      saveStickies().then(function () { renderStickies(); showToast('便签已删除'); });
      closeAllSheets();
    };
    $('mNewSame').onclick = function () { closeAllSheets(); newNoteToday(); };
    $('mMove').onclick = moveCurrentNote;
    $('mClear').onclick = function () {
      if (!window.confirm('清空当前这篇的内容？')) return;
      $('editor').innerHTML = ''; resetUndoStack(); scheduleSave(); updateCounts(); closeAllSheets();
    };
    $('mDelete').onclick = deleteCurrentNote;
    $('btnNewSameDay').onclick = function () {
      var base = state.calY + '-' + String(state.calM).padStart(2, '0') + '-' + String(new Date().getDate()).padStart(2, '0');
      if (isRemote()) {
        api('/api/newnote?date=' + base).then(function (d) { loadKeys().then(function () { openNote(d.key); }); closeAllSheets(); });
      } else newNoteToday();
      closeAllSheets();
    };
    $('calPrev').onclick = function () { state.calM--; if (state.calM < 1) { state.calM = 12; state.calY--; } renderCalendar(); };
    $('calNext').onclick = function () { state.calM++; if (state.calM > 12) { state.calM = 1; state.calY++; } renderCalendar(); };
    $('calYear').onchange = function () { state.calY = Number(this.value); renderCalendar(); };
    $('calMonth').onchange = function () { state.calM = Number(this.value); renderCalendar(); };
    $('searchInput').oninput = function () { doSearch(this.value); };

    document.querySelectorAll('.fmt-btn[data-act]').forEach(function (b) {
      b.onclick = function () { execFmt(b.getAttribute('data-act')); };
    });
    document.querySelectorAll('#colorPop button').forEach(function (b) {
      b.onclick = function () {
        var c = b.getAttribute('data-color');
        if (c === 'inherit') document.execCommand('foreColor', false, isDark() ? '#eaf1ff' : '#16253d');
        else document.execCommand('foreColor', false, c);
        $('colorPop').style.display = 'none';
        scheduleUndoCommit(); scheduleSave();
      };
    });

    var ed = $('editor');
    ed.addEventListener('keydown', function (e) { if (e.key === 'Enter') handleEnter(e); });
    ed.addEventListener('compositionstart', function () { state.composing = true; });
    ed.addEventListener('compositionend', function () { state.composing = false; scheduleUndoCommit(); scheduleSave(); updateCounts(); });
    ed.addEventListener('input', function () {
      if (state.composing) return;
      scheduleUndoCommit(); scheduleSave(); updateCounts(); updateFormatButtons();
    });
    ed.addEventListener('paste', function (e) {
      e.preventDefault();
      var txt = (e.clipboardData || window.clipboardData).getData('text/plain');
      document.execCommand('insertText', false, txt);
    });
    document.addEventListener('selectionchange', function () {
      if (document.activeElement === ed) updateFormatButtons();
    });

    // 显示效果
    document.querySelectorAll('#glassModes .mode-card').forEach(function (b) {
      b.onclick = function () { S.glass = b.getAttribute('data-mode'); saveSettings(); applySettings(); showToast('显示效果已切换'); };
    });
    document.querySelectorAll('#navSeg button').forEach(function (b) {
      b.onclick = function () { S.nav = b.getAttribute('data-val'); saveSettings(); applySettings(); showToast('导航栏样式已切换'); };
    });
    document.querySelectorAll('#iconSeg button').forEach(function (b) {
      b.onclick = function () {
        S.icon = b.getAttribute('data-val');
        saveSettings(); applySettings();
        showToast('桌面图标已切换，桌面未刷新请稍候');
      };
    });
    [['rngBlur', 'blur', 'valBlur', 'px'], ['rngAlpha', 'alpha', 'valAlpha', '%'],
     ['rngRadius', 'radius', 'valRadius', 'px'], ['rngGloss', 'gloss', 'valGloss', '%']].forEach(function (cfg) {
      $(cfg[0]).oninput = function () {
        S[cfg[1]] = Number(this.value); $(cfg[2]).textContent = this.value + cfg[3];
        saveSettings(); applySettings();
      };
    });
    $('swAmbient').onchange = function () { S.ambient = this.checked; saveSettings(); applySettings(); };
    document.querySelectorAll('#themeSeg button').forEach(function (b) {
      b.onclick = function () { S.theme = b.getAttribute('data-val'); saveSettings(); applySettings(); };
    });
    document.querySelectorAll('#accentDots button').forEach(function (b) {
      b.onclick = function () { S.accent = b.getAttribute('data-val'); saveSettings(); applySettings(); };
    });
    document.querySelectorAll('#fontSizeSeg button').forEach(function (b) {
      b.onclick = function () { S.fontSize = Number(b.getAttribute('data-val')); saveSettings(); applySettings(); };
    });
    $('btnSaveUrl').onclick = function () {
      S.nasUrl = $('nasUrl').value.trim().replace(/\/+$/, '');
      saveSettings(); refreshSyncLabel();
      if (!S.nasUrl) { showToast('已切换为本地模式'); refreshAll(); return; }
      api('/api/health').then(function (d) {
        setSyncState('on', '飞牛同步', apiBase() + ' · v' + (d.version || ''));
        showToast('连接成功');
        refreshAll();
      }).catch(function (e) {
        setSyncState('err', '连接失败', e.message);
        showToast('连接失败：' + e.message);
      });
    };
    $('btnSyncNow').onclick = function () {
      if (!isRemote()) { showToast('未设置飞牛地址，当前为本地模式'); return; }
      api('/api/health').then(function () { refreshAll(); showToast('同步完成'); })
        .catch(function (e) { showToast('同步失败：' + e.message); });
    };
    $('btnExport').onclick = doExport;
    $('btnImport').onclick = doImport;

    if (window.matchMedia) {
      var mq = window.matchMedia('(prefers-color-scheme: dark)');
      var onChange = function () { if (S.theme === 'auto') applySettings(); };
      if (mq.addEventListener) mq.addEventListener('change', onChange);
      else if (mq.addListener) mq.addListener(onChange);
    }
  }

  /* ---------- 启动 ---------- */
  function refreshAll() {
    return Promise.all([loadKeys(), loadStickies()]).then(function () {
      renderDateStrip(); renderStickies();
      if (!state.key || (state.keys.indexOf(state.key) < 0 && state.keys.length)) state.key = state.keys[0];
      return openNote(state.key || todayStr());
    });
  }
  function init() {
    applySettings();
    bindUI();
    refreshSyncLabel();
    refreshAll();
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();

  // 供原生层与调试调用
  window.__dn = { openNote: openNote, switchTab: switchTab, applyInsets: applyInsets, applySettings: applySettings, settings: function () { return S; } };
})();
