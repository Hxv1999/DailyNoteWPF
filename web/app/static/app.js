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
    lastUpdated: '',
    syncTimer: null,
    applyingRemote: false,
    ctxLink: null,
    ctxRange: null,
    confirmCb: null,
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
      item.addEventListener('click', function () {
        switchDate(d);
        if (isNarrow()) setSidebarCollapsed(true);  // 竖屏选完日期自动收起
      });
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
      state.lastUpdated = r.updated || '';
      resetUndoStack();
      updateCounts();
      setSaveState('已保存');
    });
  }

  // ---------- 自动同步：检测共享目录里 .hx 是否被 Windows 端改过 ----------
  function checkRemoteChange() {
    if (!state.current || state.dirty || state.composing || state.applyingRemote) return;
    api('/api/note?date=' + encodeURIComponent(state.current)).then(function (r) {
      if (!state.current || state.dirty || state.composing || state.applyingRemote) return;
      var remote = r.updated || '';
      if (!remote || remote === state.lastUpdated) return;
      // 对端改了：整篇重载并恢复光标，避免打断用户（此时本地无未保存内容）。
      var caret = getCaretGlobalOffset();
      state.applyingRemote = true;
      $('editor').innerHTML = r.html || '';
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
  function syncFormatButtons() {
    // 反映当前选区是否为加粗/下划线，避免按钮状态与正文不一致
    var b = $('boldBtn'), u = $('underlineBtn');
    try {
      if (b) b.classList.toggle('active', document.queryCommandState('bold'));
      if (u) u.classList.toggle('active', document.queryCommandState('underline'));
    } catch (e) { }
  }
  function stepFontSize(delta) {
    var sel = $('fontSize');
    var cur = parseInt(sel.value, 10) || 16;
    var list = Array.prototype.map.call(sel.options, function (o) { return parseInt(o.value, 10); });
    var idx = list.indexOf(cur);
    if (idx < 0) idx = 3;
    var nextIdx = Math.max(0, Math.min(list.length - 1, idx + delta));
    sel.value = String(list[nextIdx]);
    execFormat('fontSize', fontSizeToLegacy(list[nextIdx]));
  }
  // execCommand('fontSize') 只接受 1~7 的传统字号，需把像素字号映射到最接近的档位。
  function fontSizeToLegacy(px) {
    if (px <= 12) return '2';
    if (px <= 14) return '3';
    if (px <= 16) return '4';
    if (px <= 18) return '4';
    if (px <= 24) return '5';
    if (px <= 36) return '6';
    return '7';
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
      restoreSelection(state.ctxRange);
      execFormat('fontSize', fontSizeToLegacy(parseInt(this.value, 10) || 16));
    });
    $('fontSizeDown').addEventListener('click', function () { stepFontSize(-1); });
    $('fontSizeUp').addEventListener('click', function () { stepFontSize(1); });
    $('boldBtn').addEventListener('click', function () { execFormat('bold'); });
    $('underlineBtn').addEventListener('click', function () { execFormat('underline'); });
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
  function resetUndoStack() {
    state.undoStack = [$('editor').innerHTML];
    state.undoPos = 0;
    clearTimeout(state.undoTimer);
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
    if (!state.dirty || !state.current) return;
    clearTimeout(state.saveTimer);
    var editor = $('editor');
    // 只读取当前 DOM 保存，绝不重写 innerHTML —— 重写会重置光标，
    // 导致「输入 1. 变成 .1」和「回车后光标往上蹦」。编号在回车/删除时已排好。
    var html = editor.innerHTML;
    var text = editorPlainText();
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
      var rprefix = (rnext && !rnext.exitList) ? rnext.prefix : '';
      var added = makeLine(rprefix);
      editor.insertBefore(added, block.nextSibling);
      setCaret(added, rprefix.length);
      var rcaret2 = getCaretGlobalOffset();
      renumberEditor();
      setCaretGlobalOffset(rcaret2);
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
    $('settingsPanel').style.display = 'flex';
  }
  function closeSettings() { $('settingsPanel').style.display = 'none'; }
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
    state.settings.paper_color = $('paperColor').value;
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
  }
  function initSidebar() {
    var toggle = $('sidebarToggle');
    var mask = $('sidebarMask');
    // 初始：窄屏收起，宽屏展开
    setSidebarCollapsed(isNarrow());
    if (toggle) toggle.addEventListener('click', function () {
      var sb = $('sidebar');
      setSidebarCollapsed(!sb.classList.contains('collapsed'));
    });
    if (mask) mask.addEventListener('click', function () { setSidebarCollapsed(true); });
    // 窗口尺寸变化：宽窄切换时同步默认状态
    var onResize = function () { setSidebarCollapsed(isNarrow()); };
    if (narrowQuery && narrowQuery.addEventListener) narrowQuery.addEventListener('change', onResize);
    else if (narrowQuery && narrowQuery.addListener) narrowQuery.addListener(onResize);
    else window.addEventListener('resize', onResize);
  }

  // ---------- 初始化 ----------
  function init() {
    var editor = $('editor');

    initFormatBar();
    initSidebar();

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
      if (isNarrow()) setSidebarCollapsed(true);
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

    // 每 2 秒检查一次对端是否修改了当前笔记
    state.syncTimer = setInterval(checkRemoteChange, 2000);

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
