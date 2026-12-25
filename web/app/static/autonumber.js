/* 每日速记 Web 版 —— 多规则编号引擎（移植自桌面版 AutoNumber.cs）
 * 占位符：{n}=阿拉伯数字 {A}=大写字母 {a}=小写字母 {C}=中文数字 {O}=圈号
 * 行为与桌面版一致：多规则同时启用、回车延续、删除后重排、普通文字不打断计数。
 */
(function (global) {
  'use strict';

  var TOKENS = ['{n}', '{A}', '{a}', '{C}', '{O}'];
  var CN_DIGITS = '一二三四五六七八九十百零';
  var CN = ['', '一', '二', '三', '四', '五', '六', '七', '八', '九'];

  function letterOf(n, lower) {
    var s = '';
    while (n > 0) { n--; s = String.fromCharCode(65 + (n % 26)) + s; n = Math.floor(n / 26); }
    if (!s) s = 'A';
    return lower ? s.toLowerCase() : s;
  }
  function letterToInt(s) {
    var n = 0;
    s = String(s).toUpperCase();
    for (var i = 0; i < s.length; i++) {
      var c = s.charCodeAt(i) - 64;
      if (c >= 1 && c <= 26) n = n * 26 + c;
    }
    return n;
  }
  function circledOf(n) {
    if (n >= 1 && n <= 20) return String.fromCharCode(0x2460 + n - 1);
    if (n >= 21 && n <= 50) return String.fromCharCode(0x3251 + n - 21);
    return '(' + n + ')';
  }
  function chineseOf(n) {
    if (n <= 0 || n > 999) return String(n);
    var s = '';
    var h = Math.floor(n / 100), t = Math.floor((n % 100) / 10), o = n % 10;
    if (h > 0) s += CN[h] + '百';
    if (t > 0) {
      if (!(h > 0 && t === 1)) s += CN[t];
      s += '十';
    } else if (h > 0 && o > 0) s += '零';
    if (o > 0) s += CN[o];
    return s;
  }
  function chineseToInt(s) {
    var total = 0, cur = 0;
    for (var i = 0; i < s.length; i++) {
      var ch = s[i], idx = CN.indexOf(ch);
      if (idx > 0) cur = idx;
      else if (ch === '零') cur = 0;
      else if (ch === '十') { total += (cur === 0 ? 1 : cur) * 10; cur = 0; }
      else if (ch === '百') { total += (cur === 0 ? 1 : cur) * 100; cur = 0; }
    }
    return total + cur;
  }

  function normalizeRule(r) {
    r = r || {};
    var name = (r.name || '').trim() || '未命名';
    var template = (r.template || '').trim() || '{n}.';
    var start = parseInt(r.start, 10);
    if (isNaN(start) || start < 1) start = 1;
    if (start > 9999) start = 9999;
    return { name: name, template: template, start: start, enabled: r.enabled !== false };
  }

  function enabledRules(rules) {
    var list = (rules && rules.length) ? rules : DEFAULT_RULES();
    return list.map(normalizeRule).filter(function (r) { return r.enabled; });
  }

  function DEFAULT_RULES() {
    return [
      { name: '数字点', template: '{n}.', start: 1, enabled: true },
      { name: '数字顿号', template: '{n}、', start: 1, enabled: true },
      { name: '括号数字', template: '({n})', start: 1, enabled: true },
      { name: '大写字母', template: '{A}.', start: 1, enabled: true },
      { name: '圈号', template: '{O}', start: 1, enabled: true },
      { name: '中文数字', template: '{C}、', start: 1, enabled: true },
      { name: '多级数字', template: '{n}.{n}', start: 1, enabled: true },
    ];
  }

  function splitTemplate(template) {
    if (!template) return null;
    for (var k = 0; k < TOKENS.length; k++) {
      var t = TOKENS[k];
      var first = template.indexOf(t);
      if (first < 0) continue;
      var cnt = 0, pos = 0;
      while ((pos = template.indexOf(t, pos)) >= 0) { cnt++; pos += t.length; }
      var prefix = template.substring(0, first);
      var suffix = template.substring(first + t.length);
      if (cnt > 1) suffix = suffix.split(t).join('');
      return { prefix: prefix, token: t, suffix: suffix, count: cnt };
    }
    return null;
  }

  function formatValue(v, token) {
    switch (token) {
      case '{A}': return letterOf(v, false);
      case '{a}': return letterOf(v, true);
      case '{C}': return chineseOf(v);
      case '{O}': return circledOf(v);
      default: return String(v);
    }
  }

  function isMultiLevel(rule) {
    var sp = splitTemplate(rule.template);
    return !!sp && sp.count >= 2 && sp.token === '{n}';
  }

  function render(rule, value) {
    var sp = splitTemplate(rule.template);
    if (!sp) return value + '.';
    return sp.prefix + formatValue(value, sp.token) + sp.suffix;
  }

  function renderMulti(rule, parent, child) {
    var res = rule.template;
    var first = res.indexOf('{n}');
    if (first < 0) return parent + '.' + child;
    res = res.substring(0, first) + parent + res.substring(first + 3);
    var second = res.indexOf('{n}');
    if (second < 0) return res;
    res = res.substring(0, second) + child + res.substring(second + 3);
    return res;
  }

  function tryParseNumber(line, prefix, token, suffix) {
    if (!line) return null;
    var i = 0;
    while (i < line.length && (line[i] === ' ' || line[i] === '\t')) i++;
    var indentLen = i;
    if (prefix.length > 0) {
      if (line.substring(i, i + prefix.length) !== prefix) return null;
      i += prefix.length;
    }
    var numStart = i;
    if (token === '{n}') { while (i < line.length && /\d/.test(line[i])) i++; }
    else if (token === '{A}') { while (i < line.length && line[i] >= 'A' && line[i] <= 'Z') i++; }
    else if (token === '{a}') { while (i < line.length && line[i] >= 'a' && line[i] <= 'z') i++; }
    else if (token === '{C}') { while (i < line.length && CN_DIGITS.indexOf(line[i]) >= 0) i++; }
    else if (token === '{O}') {
      while (i < line.length && ((line.charCodeAt(i) >= 0x2460 && line.charCodeAt(i) <= 0x2473) ||
        (line.charCodeAt(i) >= 0x3251 && line.charCodeAt(i) <= 0x327f))) i++;
    } else { while (i < line.length && /\d/.test(line[i])) i++; }
    if (i === numStart) return null;
    var numStr = line.substring(numStart, i);
    if (suffix.length > 0) {
      if (line.substring(i, i + suffix.length) !== suffix) return null;
      i += suffix.length;
    }
    // 单层规则（如 "{n}."）不能以「数字.数字」中的第一段为编号：
    // 日期 2026.12.22 / 11.11 会被误截成 2026. / 11.，重排后变成 1.12.22 / 1.11。
    if (/\.$/.test(suffix) && i < line.length && /\d/.test(line[i])) return null;
    var numberEnd = i;
    var g = i;
    while (g < line.length && (line[g] === ' ' || line[g] === '\t')) g++;
    var gap = line.substring(i, g);
    var value = 0;
    if (token === '{A}' || token === '{a}') value = letterToInt(numStr);
    else if (token === '{C}') value = chineseToInt(numStr);
    else if (token === '{O}') {
      var c0 = numStr.charCodeAt(0);
      value = c0 <= 0x2473 ? c0 - 0x2460 + 1 : c0 - 0x3251 + 21;
    } else value = parseInt(numStr, 10) || 0;
    if (value <= 0) return null;
    return { indentLen: indentLen, value: value, numberEnd: numberEnd, gap: gap };
  }

  var MULTI_RE = /^([ \t]*)([0-9]+(?:\.[0-9]+)+)([ \t]*)/;

  function tryMatchLine(line, rules) {
    if (!line) return null;
    // 多级优先
    for (var i = 0; i < rules.length; i++) {
      var rule = rules[i];
      if (!isMultiLevel(rule)) continue;
      var m = MULTI_RE.exec(line);
      if (!m) continue;
      var seg = m[2].split('.');
      // 多级编号模板只有两个占位符，只接受恰好两段（如 11.11 / 1.2）。
      // 三段及以上（如日期 2026.12.22）不是编号，原样保留，避免被截断成 2026.12。
      if (seg.length !== 2) continue;
      var parent = parseInt(seg[0], 10) || 0;
      var child = seg.length >= 2 ? (parseInt(seg[1], 10) || 1) : 1;
      return {
        rule: rule, indent: m[1], parts: [parent, child],
        numberEnd: m[1].length + m[2].length, gap: m[3]
      };
    }
    // 单层
    for (var j = 0; j < rules.length; j++) {
      var r2 = rules[j];
      if (isMultiLevel(r2)) continue;
      var sp = splitTemplate(r2.template);
      if (!sp) continue;
      var parsed = tryParseNumber(line, sp.prefix, sp.token, sp.suffix);
      if (!parsed) continue;
      return {
        rule: r2, indent: line.substring(0, parsed.indentLen),
        parts: [parsed.value], numberEnd: parsed.numberEnd, gap: parsed.gap
      };
    }
    return null;
  }

  /** 空行/普通文字行：标记所有在用的编号序列为“已中断”，下次手写编号视为新起点。 */
  function markInterrupted(interrupted, counters, rules) {
    Object.keys(counters).forEach(function (k) { interrupted[k] = true; });
    rules.forEach(function (r) { interrupted[r.template] = true; });
  }

  /** 全文重排：返回新的行数组（行数不变）。 */
  function renumberLines(lines, rules) {
    if (!lines || !lines.length) return lines;
    rules = enabledRules(rules);
    var counters = {}, interrupted = {};
    var out = new Array(lines.length);
    for (var i = 0; i < lines.length; i++) {
      var line = lines[i];
      if (!line.trim()) {
        markInterrupted(interrupted, counters, rules);
        out[i] = line;
        continue;
      }
      var m = tryMatchLine(line, rules);
      if (m) {
        var isMulti = m.parts.length >= 2;
        // 多级编号按「模板+父号」分序列：11.11 与 1.1 互不干扰。
        var key = isMulti ? m.rule.template + '\u0001' + m.parts[0] : m.rule.template;
        var follows = (key in counters) && !interrupted[key];
        var body;
        if (isMulti) {
          // 保留用户手写的父号与子号：日期（如 11.11）不被强制改成 1.1。
          // 只有紧接着同一父号的连续行才顺延子号。
          var child = follows ? counters[key] + 1 : m.parts[1];
          counters[key] = child;
          delete interrupted[key];
          body = renderMulti(m.rule, m.parts[0], child);
        } else {
          var startValue = m.rule.start;
          var value = m.parts[0];
          var order = (!follows && value === startValue) ? 0 : ((key in counters) ? counters[key] + 1 : 0);
          counters[key] = order;
          delete interrupted[key];
          body = render(m.rule, m.rule.start + order);
        }
        var content = line.substring(m.numberEnd + m.gap.length);
        out[i] = m.indent + body + m.gap + content;
      } else {
        markInterrupted(interrupted, counters, rules);
        out[i] = line;
      }
    }
    return out;
  }

  /** 回车：根据光标前内容算出下一行编号前缀。exitList=true 表示空编号行应退出列表。 */
  function nextPrefix(beforeCaretInLine, rules) {
    rules = enabledRules(rules);
    if (!rules.length) return null;
    var m = tryMatchLine(beforeCaretInLine, rules);
    if (!m) return null;
    var contentAfter = beforeCaretInLine.substring(m.numberEnd + m.gap.length);
    if (!contentAfter.trim()) return { prefix: '', exitList: true };
    var body = m.parts.length >= 2
      ? renderMulti(m.rule, m.parts[0], m.parts[1] + 1)
      : render(m.rule, m.parts[0] + 1);
    return { prefix: m.indent + body + (m.gap.length > 0 ? m.gap : ' '), exitList: false };
  }

  /** 从指定行起重新编号：restart=true 从 start 开始；false 接续前面最近同规则编号+1。 */
  function setNumberAt(lines, rules, index, restart) {
    if (!lines || index < 0 || index >= lines.length) return lines;
    rules = enabledRules(rules);
    var res = lines.slice();
    var first = tryMatchLine(lines[index], rules);
    if (!first) return res;
    var key = first.rule.template;
    var next;
    if (restart) next = first.rule.start;
    else {
      var last = 0;
      for (var j = 0; j < index; j++) {
        var mm = tryMatchLine(lines[j], rules);
        if (mm && mm.rule.template === key) last = mm.parts.length >= 2 ? mm.parts[1] : mm.parts[0];
      }
      next = last + 1;
    }
    for (var i = index; i < res.length; i++) {
      var m = tryMatchLine(lines[i], rules);
      if (!m || m.rule.template !== key) continue;
      var body = m.parts.length >= 2 ? renderMulti(m.rule, m.parts[0], next) : render(m.rule, next);
      var contentStart = m.numberEnd + m.gap.length;
      res[i] = m.indent + body + m.gap + lines[i].substring(contentStart);
      next++;
    }
    return res;
  }

  function leadingNumberLength(line, rules) {
    rules = enabledRules(rules);
    var m = tryMatchLine(line, rules);
    return m ? m.numberEnd + m.gap.length : 0;
  }

  global.AutoNumber = {
    DEFAULT_RULES: DEFAULT_RULES,
    normalizeRule: normalizeRule,
    enabledRules: enabledRules,
    splitTemplate: splitTemplate,
    isMultiLevel: isMultiLevel,
    isValidTemplate: function (t) { return !!splitTemplate(t); },
    renumberLines: renumberLines,
    nextPrefix: nextPrefix,
    setNumberAt: setNumberAt,
    leadingNumberLength: leadingNumberLength,
    tryMatchLine: tryMatchLine
  };
})(window);
