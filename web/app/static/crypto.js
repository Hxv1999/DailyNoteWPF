/* 每日速记 Web 端 —— 纯前端加密/哈希工具（无第三方依赖，离线可用）
 * item 加密格式与 Windows 桌面端完全一致（DNENC1）：
 *   DNENC1$iterations$saltB64$ivB64$cipherB64$macB64
 *   key = PBKDF2-HMAC-SHA256(password, salt, iterations, 32)
 *   encKey = HMAC-SHA256(key, "dn-enc") / macKey = HMAC-SHA256(key, "dn-mac")
 *   keystream_i = HMAC-SHA256(encKey, iv || uint32_be(i))
 *   mac = HMAC-SHA256(macKey, iv || ciphertext)
 */
(function (global) {
  'use strict';

  var K = [
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
  ];

  function rotr(x, n) { return (x >>> n) | (x << (32 - n)); }

  function utf8Bytes(str) {
    if (typeof TextEncoder !== 'undefined') return new TextEncoder().encode(str);
    var out = [];
    for (var i = 0; i < str.length; i++) {
      var c = str.charCodeAt(i);
      if (c < 0x80) out.push(c);
      else if (c < 0x800) out.push(0xc0 | (c >> 6), 0x80 | (c & 63));
      else if (c >= 0xd800 && c <= 0xdbff && i + 1 < str.length) {
        var c2 = str.charCodeAt(++i);
        var cp = 0x10000 + ((c - 0xd800) << 10) + (c2 - 0xdc00);
        out.push(0xf0 | (cp >> 18), 0x80 | ((cp >> 12) & 63), 0x80 | ((cp >> 6) & 63), 0x80 | (cp & 63));
      } else out.push(0xe0 | (c >> 12), 0x80 | ((c >> 6) & 63), 0x80 | (c & 63));
    }
    return new Uint8Array(out);
  }

  function utf8Decode(bytes) {
    if (typeof TextDecoder !== 'undefined') return new TextDecoder('utf-8').decode(bytes);
    var s = '';
    for (var i = 0; i < bytes.length;) {
      var b = bytes[i++];
      if (b < 0x80) s += String.fromCharCode(b);
      else if (b < 0xe0) s += String.fromCharCode(((b & 31) << 6) | (bytes[i++] & 63));
      else if (b < 0xf0) s += String.fromCharCode(((b & 15) << 12) | ((bytes[i++] & 63) << 6) | (bytes[i++] & 63));
      else {
        var cp = ((b & 7) << 18) | ((bytes[i++] & 63) << 12) | ((bytes[i++] & 63) << 6) | (bytes[i++] & 63);
        cp -= 0x10000;
        s += String.fromCharCode(0xd800 + (cp >> 10), 0xdc00 + (cp & 1023));
      }
    }
    return s;
  }

  function sha256(bytes) {
    var h0 = 0x6a09e667, h1 = 0xbb67ae85, h2 = 0x3c6ef372, h3 = 0xa54ff53a;
    var h4 = 0x510e527f, h5 = 0x9b05688c, h6 = 0x1f83d9ab, h7 = 0x5be0cd19;
    var len = bytes.length;
    var padded = new Uint8Array(((len + 9 + 63) >> 6) << 6);
    padded.set(bytes);
    padded[len] = 0x80;
    var dv = new DataView(padded.buffer);
    var bits = len * 8;
    dv.setUint32(padded.length - 8, Math.floor(bits / 4294967296));
    dv.setUint32(padded.length - 4, bits >>> 0);
    var w = new Array(64);
    for (var off = 0; off < padded.length; off += 64) {
      for (var i = 0; i < 16; i++) w[i] = dv.getUint32(off + i * 4);
      for (i = 16; i < 64; i++) {
        var x = w[i - 15], y = w[i - 2];
        var s0 = rotr(x, 7) ^ rotr(x, 18) ^ (x >>> 3);
        var s1 = rotr(y, 17) ^ rotr(y, 19) ^ (y >>> 10);
        w[i] = (w[i - 16] + s0 + w[i - 7] + s1) | 0;
      }
      var a = h0, b = h1, c = h2, d = h3, e = h4, f = h5, g = h6, hh = h7;
      for (i = 0; i < 64; i++) {
        var S1 = rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25);
        var ch = (e & f) ^ ((~e) & g);
        var t1 = (hh + S1 + ch + K[i] + w[i]) | 0;
        var S0 = rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22);
        var maj = (a & b) ^ (a & c) ^ (b & c);
        var t2 = (S0 + maj) | 0;
        hh = g; g = f; f = e; e = (d + t1) | 0;
        d = c; c = b; b = a; a = (t1 + t2) | 0;
      }
      h0 = (h0 + a) | 0; h1 = (h1 + b) | 0; h2 = (h2 + c) | 0; h3 = (h3 + d) | 0;
      h4 = (h4 + e) | 0; h5 = (h5 + f) | 0; h6 = (h6 + g) | 0; h7 = (h7 + hh) | 0;
    }
    var out = new Uint8Array(32);
    var hs = [h0, h1, h2, h3, h4, h5, h6, h7];
    for (i = 0; i < 8; i++) {
      out[i * 4] = (hs[i] >>> 24) & 255;
      out[i * 4 + 1] = (hs[i] >>> 16) & 255;
      out[i * 4 + 2] = (hs[i] >>> 8) & 255;
      out[i * 4 + 3] = hs[i] & 255;
    }
    return out;
  }

  function concat(a, b) {
    var out = new Uint8Array(a.length + b.length);
    out.set(a, 0); out.set(b, a.length);
    return out;
  }

  function hmac(key, msg) {
    var k = key.length > 64 ? sha256(key) : key;
    var pad = new Uint8Array(64);
    pad.set(k, 0);
    var ipad = new Uint8Array(64 + msg.length);
    for (var i = 0; i < 64; i++) ipad[i] = pad[i] ^ 0x36;
    ipad.set(msg, 64);
    var inner = sha256(ipad);
    var opad = new Uint8Array(64 + 32);
    for (i = 0; i < 64; i++) opad[i] = pad[i] ^ 0x5c;
    opad.set(inner, 64);
    return sha256(opad);
  }

  function pbkdf2(passwordBytes, salt, iterations) {
    var block = concat(salt, new Uint8Array([0, 0, 0, 1]));
    var u = hmac(passwordBytes, block);
    var t = u.slice();
    for (var i = 1; i < iterations; i++) {
      u = hmac(passwordBytes, u);
      for (var j = 0; j < 32; j++) t[j] ^= u[j];
    }
    return t;
  }

  function toB64(bytes) {
    var s = '';
    var chunk = 0x8000;
    for (var i = 0; i < bytes.length; i += chunk) {
      s += String.fromCharCode.apply(null, bytes.subarray(i, Math.min(bytes.length, i + chunk)));
    }
    return btoa(s);
  }
  function fromB64(str) {
    var bin = atob(str);
    var out = new Uint8Array(bin.length);
    for (var i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
    return out;
  }
  function randomBytes(n) {
    var out = new Uint8Array(n);
    if (global.crypto && global.crypto.getRandomValues) global.crypto.getRandomValues(out);
    else for (var i = 0; i < n; i++) out[i] = Math.floor(Math.random() * 256);
    return out;
  }
  function uint32be(n) {
    return new Uint8Array([(n >>> 24) & 255, (n >>> 16) & 255, (n >>> 8) & 255, n & 255]);
  }

  var ITERATIONS = 30000;
  var PREFIX = 'DNENC1';

  function deriveKeys(password, salt, iterations) {
    var key = pbkdf2(utf8Bytes(password), salt, iterations);
    return {
      enc: hmac(key, utf8Bytes('dn-enc')),
      mac: hmac(key, utf8Bytes('dn-mac'))
    };
  }

  function encryptText(password, plaintext) {
    var salt = randomBytes(16);
    var iv = randomBytes(16);
    var keys = deriveKeys(password, salt, ITERATIONS);
    var pt = utf8Bytes(plaintext);
    var ct = new Uint8Array(pt.length);
    var counter = 0, pos = 0;
    while (pos < pt.length) {
      var ks = hmac(keys.enc, concat(iv, uint32be(counter++)));
      for (var j = 0; j < ks.length && pos < pt.length; j++, pos++) ct[pos] = pt[pos] ^ ks[j];
    }
    var mac = hmac(keys.mac, concat(iv, ct));
    return PREFIX + '$' + ITERATIONS + '$' + toB64(salt) + '$' + toB64(iv) + '$' + toB64(ct) + '$' + toB64(mac);
  }

  function decryptText(password, token) {
    if (typeof token !== 'string') throw new Error('密文无效');
    var parts = token.split('$');
    if (parts.length !== 6 || parts[0] !== PREFIX) throw new Error('密文格式无效');
    var iterations = parseInt(parts[1], 10);
    if (!iterations || iterations < 1 || iterations > 2000000) throw new Error('密文参数无效');
    var salt = fromB64(parts[2]), iv = fromB64(parts[3]), ct = fromB64(parts[4]), mac = fromB64(parts[5]);
    var keys = deriveKeys(password, salt, iterations);
    var expect = hmac(keys.mac, concat(iv, ct));
    var diff = 0;
    if (expect.length !== mac.length) throw new Error('密码错误或数据已损坏');
    for (var i = 0; i < expect.length; i++) diff |= expect[i] ^ mac[i];
    if (diff !== 0) throw new Error('密码错误或数据已损坏');
    var pt = new Uint8Array(ct.length);
    var counter = 0, pos = 0;
    while (pos < ct.length) {
      var ks = hmac(keys.enc, concat(iv, uint32be(counter++)));
      for (var j = 0; j < ks.length && pos < ct.length; j++, pos++) pt[pos] = ct[pos] ^ ks[j];
    }
    return utf8Decode(pt);
  }

  function sha256Hex(str) {
    var d = sha256(utf8Bytes(str));
    var h = '';
    for (var i = 0; i < d.length; i++) {
      var v = d[i].toString(16);
      h += v.length < 2 ? '0' + v : v;
    }
    return h;
  }

  global.DNCrypto = {
    sha256Hex: sha256Hex,
    encryptText: encryptText,
    decryptText: decryptText,
    ITERATIONS: ITERATIONS
  };
})(typeof window !== 'undefined' ? window : globalThis);
