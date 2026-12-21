/* 每日速记 Web 版主逻辑 */
(function () {
  'use strict';

  var $ = function (id) { return document.getElementById(id); };
  var AN = window.AutoNumber;

  var state = {
    dates: [],
    current: '',
    settings: null,
    dirty: false,
    saveTimer: null,
    composing: false,
    ctxLink: null,
    ctxRange: null,
    confirmCb: null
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
  function api(path, opts) {
    return fetch(path, opts).then(function (r) { return r.json(); });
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
  function applyTheme() {
    var dark = isDark();
    document.body.classList.toggle('dark', dark);
    var pc = (state.settings && state.settings.paper_color) || '经典';
    var colors = PAPER_COLORS[pc] || PAPER_COLORS['经典'];
    $('editor').style.background = dark ? colors.dark : colors.light;
    $('themeBtn').textContent = dark ? '☀️' : '🌙';
    // 设置面板分段按钮
    var mode = state.settings ? state.settings.theme : 'light';
    document.querySelectorAll('#themeSeg button').forEach(function (b) {
      b.classList.toggle('active', b.getAttribute('data-v') === mode);
    });
    var sel = $('paperColor');
    if (sel) sel.value = pc;
  }

  // ---------- 日期列表 ----------
  function renderDates() {
    var list = $('dateList');
    list.innerHTML = '';
    state.dates.forEach(function (d) {
      var item = document.createElement('div');
      item.className = 'date-item' + (d === state.current ? ' active' : '');
      item.setAttribute('data-date', d);
      var label = document.createElement('span');
      label.textContent = d;
      var prev = document.createElement('span');
      prev.className = 'preview';
      prev.textContent = d === todayStr() ? '今天' : '';
      item.appendChild(label); item.appendChild(prev);
      item.addEventListener('click', function () { switchDate(d); });
      list.appendChild(item);
    });
    $('dateCount').textContent = state.dates.length + ' 篇';
  }

  function loadDates() {
    return api('/api/dates').then(function (r) {
      state.dates = r.dates || [];
      if (state.dates.indexOf(todayStr()) < 0) state.dates.unshift(todayStr());
      state.dates.sort(); state.dates.reverse();
    });
  }

  function switchDate(date) {
    if (state.dirty) saveNow();
    state.current = date;
    $('curDate').textContent = date + (date === todayStr() ? '（今天）' : '');
    renderDates();
    api('/api/note?date=' + encodeURIComponent(date)).then(function (r) {
      $('editor').innerHTML = r.html || '';
      state.dirty = false;
      updateCounts();
      setSaveState('已保存');
    });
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
  function updateCounts() {
    var text = $('editor').innerText || '';
    $('charCount').textContent = text.length + ' 字';
  }
  function scheduleSave() {
    state.dirty = true;
    setSaveState('保存中…');
    clearTimeout(state.saveTimer);
    state.saveTimer = setTimeout(saveNow, 800);
  }
  function saveNow() {
    if (!state.dirty || !state.current) return;
    clearTimeout(state.saveTimer);
    var editor = $('editor');
    // 只读取当前 DOM 保存，绝不重写 innerHTML —— 重写会重置光标，
    // 导致「输入 1. 变成 .1」和「回车后光标往上蹦」。编号在回车/删除时已排好。
    var html = editor.innerHTML;
    var text = editor.innerText || '';
    post('/api/note', { date: state.current, html: html, text: text }).then(function () {
      state.dirty = false;
      setSaveState('已保存');
      loadDates().then(renderDates);
    }).catch(function () {
      setSaveState('保存失败');
      toast('保存失败，请稍后重试');
    });
  }

  // ---------- 编辑器：回车编号 ----------
  function getCaretBlock() {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return null;
    var node = sel.getRangeAt(0).startContainer;
    if (node.nodeType === 3) node = node.parentNode;
    while (node && node.parentNode !== $('editor')) node = node.parentNode;
    return (node && node.parentNode === $('editor')) ? node : null;
  }
  function caretOffsetIn(block) {
    var sel = window.getSelection();
    if (!sel || !sel.rangeCount) return 0;
    var range = sel.getRangeAt(0).cloneRange();
    range.selectNodeContents(block);
    range.setEnd(sel.getRangeAt(0).startContainer, sel.getRangeAt(0).startOffset);
    return range.toString().length;
  }
  function setCaret(el, offset) {
    var sel = window.getSelection();
    var range = document.createRange();
    if (el.childNodes.length === 0) { range.selectNodeContents(el); range.collapse(true); }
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

  function handleEnter(e) {
    if (e.ctrlKey || e.shiftKey || e.altKey) return;
    if (state.composing) return;
    var block = getCaretBlock();
    if (!block) return;
    var text = block.innerText || '';
    var off = caretOffsetIn(block);
    var before = text.substring(0, off);
    var after = text.substring(off);
    var next = AN.nextPrefix(before, rules());
    if (!next) return; // 非编号行，交给浏览器默认换行

    e.preventDefault();
    if (next.exitList) {
      // 空编号行回车 -> 去掉编号变空行
      block.innerHTML = '';
      var br = document.createElement('p'); br.innerHTML = '<br>';
      block.parentNode.insertBefore(br, block.nextSibling);
      setCaret(br, 0);
    } else {
      // 当前行保留光标前内容，新行插入编号 + 光标后内容
      block.innerHTML = escapeHtml(before);
      var p = document.createElement('p');
      p.innerHTML = escapeHtml(next.prefix + after);
      block.parentNode.insertBefore(p, block.nextSibling);
      setCaret(p, next.prefix.length);
    }
    // 全文重排（保持连续编号），并保持光标相对位置不跳动
    var caret = getCaretGlobalOffset();
    renumberEditor();
    setCaretGlobalOffset(caret);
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
    var text = block.innerText || '';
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

  function contextAction(act) {
    hideContextMenu();
    var editor = $('editor');
    if (act === 'bold') { document.execCommand('bold'); }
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
      var block = getCaretBlock();
      if (!block) return;
      var blocks = [];
      Array.prototype.forEach.call(editor.childNodes, function (n) { if (n.nodeType === 1) blocks.push(n); });
      var idx = blocks.indexOf(block);
      var lines = blocks.map(function (b) { return b.innerText || ''; });
      var numbered = AN.setNumberAt(lines, rules(), idx, act === 'restart');
      blocks.forEach(function (b, i) {
        if (numbered[i] !== lines[i]) b.innerHTML = escapeHtml(numbered[i]);
      });
      scheduleSave(); updateCounts();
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
    $('settingsPanel').style.display = 'flex';
  }
  function closeSettings() { $('settingsPanel').style.display = 'none'; }
  function applyDataDir() {
    var p = $('dataDirInput').value.trim();
    post('/api/data-dir', { path: p }).then(function (r) {
      if (!r || !r.ok) { toast('切换失败：' + ((r && r.error) || '未知错误')); return; }
      toast('已切换数据目录');
      loadDataDir();
      state.dates = [];
      loadDates();
    }).catch(function (e) { toast('切换失败：' + e.message); });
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
    state.settings.paper_color = $('paperColor').value;
    post('/api/settings', state.settings).then(function () {
      applyTheme();
      closeSettings();
      toast('设置已保存');
    });
  }

  // ---------- 确认框 ----------
  function confirm(msg, cb) {
    $('confirmMsg').textContent = msg;
    state.confirmCb = cb;
    $('confirmPanel').style.display = 'flex';
  }

  // ---------- 初始化 ----------
  function init() {
    var editor = $('editor');

    // 输入法合成
    editor.addEventListener('compositionstart', function () { state.composing = true; });
    editor.addEventListener('compositionend', function () {
      state.composing = false;
      // 中文上屏后补一次重排（合成期间被跳过），同样保持光标不动
      var caret = getCaretGlobalOffset();
      renumberEditor();
      if (caret >= 0) setCaretGlobalOffset(caret);
      scheduleSave(); updateCounts();
    });

    editor.addEventListener('keydown', function (e) {
      if (e.key === 'Enter') handleEnter(e);
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'b') { e.preventDefault(); document.execCommand('bold'); }
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') { e.preventDefault(); saveNow(); }
    });
    editor.addEventListener('input', function () {
      // 删除行后自动递减：输入/删除时做一次全文重排，但保持光标位置不动。
      // 输入法合成期间跳过，避免打断；合成结束后由 compositionend 补一次。
      if (!state.composing) {
        var caret = getCaretGlobalOffset();
        renumberEditor();
        if (caret >= 0) setCaretGlobalOffset(caret);
      }
      scheduleSave(); updateCounts();
    });
    editor.addEventListener('paste', handlePaste);
    editor.addEventListener('contextmenu', showContextMenu);
    editor.addEventListener('click', function (e) {
      var a = e.target.closest ? e.target.closest('a') : null;
      if (a && a.href) { e.preventDefault(); window.open(a.href, '_blank', 'noopener'); }
    });

    // 右键菜单项
    document.querySelectorAll('.cm-item').forEach(function (it) {
      it.addEventListener('click', function () { contextAction(it.getAttribute('data-act')); });
    });
    document.addEventListener('click', function (e) {
      if (!e.target.closest || !e.target.closest('#contextMenu')) hideContextMenu();
    });

    // 顶栏按钮
    $('themeBtn').addEventListener('click', function () {
      state.settings.theme = isDark() ? 'light' : 'dark';
      post('/api/settings', state.settings).then(applyTheme);
    });
    $('settingsBtn').addEventListener('click', openSettings);
    $('closeSettings').addEventListener('click', closeSettings);
    $('saveSettings').addEventListener('click', saveSettings);
    $('applyDataDir').addEventListener('click', applyDataDir);
    $('dirSelect').addEventListener('change', function () { $('dataDirInput').value = this.value; });
    document.querySelectorAll('#themeSeg button').forEach(function (b) {
      b.addEventListener('click', function () {
        document.querySelectorAll('#themeSeg button').forEach(function (x) { x.classList.remove('active'); });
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

    $('boldBtn').addEventListener('click', function () { document.execCommand('bold'); });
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
      var t = todayStr();
      if (state.dates.indexOf(t) < 0) { state.dates.unshift(t); renderDates(); }
      switchDate(t);
    });

    $('confirmCancel').addEventListener('click', function () { $('confirmPanel').style.display = 'none'; });
    $('confirmOk').addEventListener('click', function () {
      $('confirmPanel').style.display = 'none';
      if (state.confirmCb) state.confirmCb();
    });

    // 离开前保存
    window.addEventListener('beforeunload', function () { if (state.dirty) saveNow(); });

    // 跟随系统主题变化
    if (window.matchMedia) {
      window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', function () {
        if (state.settings && state.settings.theme === 'system') applyTheme();
      });
    }

    // 加载设置 + 日期
    api('/api/settings').then(function (s) {
      state.settings = s;
      applyTheme();
      return loadDates();
    }).then(function () {
      switchDate(todayStr());
    });

    // 暴露给测试
    window.__dn = { state: state, AN: AN, saveNow: saveNow, switchDate: switchDate };
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
