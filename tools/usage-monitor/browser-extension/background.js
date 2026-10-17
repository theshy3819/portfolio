"use strict";
const ENDPOINT = "http://127.0.0.1:43187/v1/browser/usage";
async function upload(message, sender) {
  if (sender.id !== chrome.runtime.id || !sender.tab?.url?.startsWith("https://claude.ai/settings/usage")) throw new Error("허용되지 않은 페이지입니다.");
  const config = await chrome.storage.local.get(["pairingKey", "profileId", "accountLabel", "managedTabId"]);
  if (!config.pairingKey) throw new Error("앱의 연결 키를 먼저 저장해주세요.");
  if (sender.tab.id !== config.managedTabId) return { ignored: true }; // Only the explicitly selected account tab.
  const snapshot = {
    profileId: config.profileId || "claude-web", source: "claude-browser", account: config.accountLabel || "브라우저 로그인 계정",
    observedAt: message.observedAt, windows: message.windows
  };
  const response = await fetch(ENDPOINT, {
    method: "POST", headers: { "Content-Type": "application/json", "Authorization": "Bearer " + config.pairingKey },
    body: JSON.stringify(snapshot), signal: AbortSignal.timeout(5000)
  });
  if (!response.ok) throw new Error(response.status === 401 ? "연결 키를 다시 확인해주세요." : "사용량 전송 실패 (" + response.status + ")");
  await chrome.storage.local.set({ lastUpdated: new Date().toISOString(), lastError: null });
  return { ok: true };
}
chrome.runtime.onMessage.addListener((message, sender, respond) => {
  if (message.type !== "usage") return false;
  upload(message, sender).then(respond).catch(async error => { await chrome.storage.local.set({ lastError: error.message }); respond({ error: error.message }); });
  return true;
});
chrome.alarms.onAlarm.addListener(async alarm => {
  if (alarm.name !== "refresh-usage") return;
  const config = await chrome.storage.local.get(["managedTabId", "autoRefresh"]);
  if (!config.autoRefresh || !config.managedTabId) return;
  try {
    const tab = await chrome.tabs.get(config.managedTabId);
    if (new URL(tab.url).origin === "https://claude.ai" && new URL(tab.url).pathname === "/settings/usage") await chrome.tabs.reload(tab.id);
    else await chrome.storage.local.set({ lastError: "연결 탭이 사용량 화면을 벗어났습니다. 다시 연결해주세요." });
  } catch { await chrome.storage.local.set({ lastError: "연결 탭이 닫혔습니다. 사용량 화면을 다시 열어주세요.", managedTabId: null }); }
});
async function ensureAlarm() {
  const { autoRefresh } = await chrome.storage.local.get("autoRefresh");
  if (autoRefresh) await chrome.alarms.create("refresh-usage", { periodInMinutes: 1 });
  else await chrome.alarms.clear("refresh-usage");
}
chrome.runtime.onStartup.addListener(ensureAlarm);
chrome.runtime.onInstalled.addListener(ensureAlarm);
chrome.storage.onChanged.addListener((changes, area) => { if (area === "local" && changes.autoRefresh) void ensureAlarm(); });
