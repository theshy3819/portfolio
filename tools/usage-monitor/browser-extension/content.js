"use strict";
let previous = "";
let timer;
function readUsage() {
  if (location.origin !== "https://claude.ai" || location.pathname !== "/settings/usage") return;
  const text = (document.querySelector("main") || document.body).innerText;
  const windows = UsageTextParser.parse(text);
  if (!windows.length) return;
  const fingerprint = JSON.stringify(windows);
  if (fingerprint === previous) return;
  previous = fingerprint;
  chrome.runtime.sendMessage({ type: "usage", windows, observedAt: new Date().toISOString() }).catch(() => { previous = ""; });
}
new MutationObserver(() => { clearTimeout(timer); timer = setTimeout(readUsage, 700); }).observe(document.body, { childList: true, subtree: true, characterData: true });
chrome.runtime.onMessage.addListener(message => { if (message.type === "read-now") { previous = ""; readUsage(); } });
readUsage();
