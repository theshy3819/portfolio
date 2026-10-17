"use strict";
const el = id => document.getElementById(id);
async function load() {
  const config = await chrome.storage.local.get(["pairingKey", "profileId", "accountLabel", "autoRefresh", "lastUpdated", "lastError"]);
  el("key").value = config.pairingKey || "";
  el("profile").value = config.profileId || "claude-web";
  el("account").value = config.accountLabel || "";
  el("auto").checked = config.autoRefresh !== false;
  el("status").textContent = config.lastError || (config.lastUpdated ? "마지막 전송: " + new Date(config.lastUpdated).toLocaleTimeString() : "앱의 연결 설정에서 키를 복사해주세요.");
}
el("connect").addEventListener("click", async () => {
  const key = el("key").value.trim(), profile = el("profile").value.trim();
  if (!/^[A-Fa-f0-9]{64}$/.test(key) || !/^[a-z0-9][a-z0-9-]{0,63}$/.test(profile)) { el("status").textContent = "연결 키와 프로필 ID를 확인해주세요."; return; }
  try {
    await chrome.storage.local.set({ pairingKey: key, profileId: profile, accountLabel: el("account").value.trim(), autoRefresh: el("auto").checked });
    // Always create a dedicated tab; leave the user's other Claude tabs untouched.
    const tab = await chrome.tabs.create({ url: "https://claude.ai/settings/usage", active: true });
    await chrome.storage.local.set({ managedTabId: tab.id, lastError: null });
    el("status").textContent = "연결 탭을 열었습니다. 로그인된 계정을 확인해주세요.";
  } catch (error) { el("status").textContent = error.message; }
});
el("refresh").addEventListener("click", async () => {
  const { managedTabId } = await chrome.storage.local.get("managedTabId");
  if (!managedTabId) { el("status").textContent = "사용량 화면부터 연결해주세요."; return; }
  try {
    const tab = await chrome.tabs.get(managedTabId);
    if (new URL(tab.url).origin !== "https://claude.ai" || new URL(tab.url).pathname !== "/settings/usage") throw new Error("연결 탭이 사용량 화면을 벗어났습니다.");
    await chrome.tabs.reload(managedTabId); el("status").textContent = "새로고침을 요청했습니다.";
  } catch (error) { el("status").textContent = error.message; }
});
void load();
