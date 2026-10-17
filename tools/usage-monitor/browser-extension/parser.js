/* Pure DOM-text parser, shared with the offline checks. Never reads cookies or page storage. */
(function (scope) {
  "use strict";
  function classify(line) {
    if (/^(?:current session|현재 세션|5[- ]?hour(?: usage| limit)?|5시간(?: 한도)?)$/i.test(line)) return { key: "five_hour", label: "5시간" };
    if (/^(?:all models|모든 모델|전체 모델)$/i.test(line)) return { key: "seven_day", label: "주간 · 모든 모델" };
    if (/^(?:sonnet only|sonnet만|sonnet 전용)$/i.test(line)) return { key: "seven_day_sonnet", label: "주간 · Sonnet" };
    if (/^(?:opus only|opus만|opus 전용)$/i.test(line)) return { key: "seven_day_opus", label: "주간 · Opus" };
    if (/^(?:weekly limit|weekly usage|주간 사용량)$/i.test(line)) return { key: "seven_day", label: "주간" };
    return null;
  }
  function parse(text) {
    const lines = text.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
    const windows = [];
    let heading = null;
    let headingIndex = -100;
    for (let i = 0; i < lines.length; i++) {
      const recognized = classify(lines[i]);
      if (recognized) { heading = recognized; headingIndex = i; continue; }
      // A percentage in another section must never be attributed to an old heading.
      if (/^(?:extra usage|추가 사용량|spending limit|지출 한도)/i.test(lines[i])) heading = null;
      const match = lines[i].match(/^(\d+(?:\.\d+)?)\s*%\s*(used|사용됨|사용|사용량|remaining|남음|남았습니다)\s*$/i)
        || lines[i].match(/^(used|사용됨|사용량|remaining|남음)\s*:?\s*(\d+(?:\.\d+)?)\s*%$/i);
      if (!match || !heading || i - headingIndex > 12) continue;
      const numberFirst = /^\d/.test(match[1]);
      const value = Number(numberFirst ? match[1] : match[2]);
      const unit = numberFirst ? match[2] : match[1];
      if (!Number.isFinite(value) || value < 0 || value > 100) continue;
      const usedPercent = /remaining|남음|남았습니다/i.test(unit) ? 100 - value : value;
      let resetText = null;
      for (let j = Math.max(headingIndex + 1, i - 3); j <= Math.min(lines.length - 1, i + 3); j++) {
        if (/reset|초기화|재설정/i.test(lines[j]) && lines[j].length <= 180) { resetText = lines[j]; break; }
      }
      windows.push({ ...heading, usedPercent, resetsAt: null, resetText });
      heading = null;
    }
    return windows;
  }
  scope.UsageTextParser = { parse };
  if (typeof module !== "undefined") module.exports = { parse };
})(globalThis);
