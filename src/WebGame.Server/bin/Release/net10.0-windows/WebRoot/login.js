"use strict";

/// <summary>读取本地区服名称，不从页面获取数据库配置。</summary>
async function loadServer() {
    try {
        const response = await fetch("/api/client-settings", { cache: "no-store" });
        if (!response.ok) throw new Error("服务尚未就绪");
        const settings = await response.json();
        document.getElementById("server-name").textContent = settings.serverName;
    } catch (error) {
        document.getElementById("login-error").textContent = error.message;
    }
}

/// <summary>提交同源账号登录；密码只在请求正文中传输，不写入浏览器存储。</summary>
async function login(event) {
    event.preventDefault();
    const button = document.getElementById("login-button");
    const message = document.getElementById("login-error");
    button.disabled = true;
    message.textContent = "";
    try {
        const response = await fetch("/api/login", {
            method: "POST", headers: { "Content-Type": "application/json" },
            body: JSON.stringify({
                account: document.getElementById("account").value,
                password: document.getElementById("password").value
            })
        });
        const result = await response.json();
        if (!response.ok || !result.ok) throw new Error(result.message || "登录失败");
        // 每个浏览器标签独立保存短期票据；角色存档始终由服务端维护。
        sessionStorage.setItem("webgame.login", JSON.stringify(result));
        document.getElementById("password").value = "";
        location.assign("/game");
    } catch (error) {
        message.textContent = error.message || "无法连接服务端";
    } finally {
        button.disabled = false;
    }
}
document.getElementById("login-form").addEventListener("submit", login);
loadServer();
