(() => {
  "use strict";
  const el = id => document.getElementById("account-" + id);
  const dialog = document.getElementById("account");
  const info = text => { el("info").textContent = text; };
  const service = "https://starlight-social.onrender.com/auth/";
  let register = false, token = "", busy = false;
  function mode(create) {
    register = create;
    el("title").textContent = create ? "Регистрация" : "Вход в Starlight";
    el("submit").textContent = create ? "Создать аккаунт" : "Войти";
    el("mode").textContent = create ? "Уже есть аккаунт? Войти" : "Создать аккаунт";
    el("hint").textContent = create ? "Ник — от 3 до 24 латинских букв, цифр или _. Пароль — от 12 символов." :
      "Используйте тот же ник и пароль, что в настройках лаунчера.";
    el("repeat-label").hidden = !create;
    el("repeat").disabled = !create;
    el("repeat").required = create;
    el("pass").minLength = create ? 12 : 1;
    el("pass").autocomplete = create ? "new-password" : "current-password";
    el("pass").value = el("repeat").value = "";
    info("");
  }
  function profile(user) {
    el("form").hidden = !!user;
    el("profile").hidden = !user;
    el("id").value = user?.id || "";
    el("open").textContent = user?.name || "Войти";
    if (user) el("title").textContent = user.name;
    else { token = ""; mode(false); }
  }
  async function request(path, method, body, bearer) {
    const headers = {};
    if (body) headers["Content-Type"] = "application/json";
    if (bearer) headers.Authorization = "Bearer " + bearer;
    let res;
    try {
      res = await fetch(service + path, {method, headers, body: body ? JSON.stringify(body) : undefined, credentials:"omit",
        redirect:"error", cache:"no-store", signal:AbortSignal.timeout(100000)});
    } catch { throw new Error("Нет связи со Starlight. Повторите попытку через минуту."); }
    if (res.status === 401) {
      if (bearer) profile(null);
      throw new Error(bearer ? "Сессия истекла. Войдите снова." : "Проверьте ник и пароль.");
    }
    if (res.status === 429) throw new Error("Много попыток. Подождите минуту.");
    if (!res.ok) throw new Error((await res.json().catch(() => null))?.error || "Сервис временно недоступен.");
    return res.status === 204 ? null : res.json();
  }
  async function run(action) {
    if (busy) return;
    busy = true;
    for (const button of dialog.querySelectorAll("button:not(#account-close)")) button.disabled = true;
    info("Связываемся со Starlight… Первый вход может занять минуту.");
    try { await action(); } catch (err) { info(err.message); }
    finally {
      busy = false;
      for (const button of dialog.querySelectorAll("button")) button.disabled = false;
    }
  }
  el("open").onclick = () => {
    dialog.showModal();
    if (token) run(async () => { profile(await request("me","GET",null,token)); info(""); });
    else el("name").focus();
  };
  el("close").onclick = () => dialog.close();
  dialog.onclose = () => { el("pass").value = el("repeat").value = ""; if (!busy) info(""); };
  el("mode").onclick = () => mode(!register);
  el("form").onsubmit = event => {
    event.preventDefault();
    const password = el("pass").value;
    if (register && password !== el("repeat").value) return info("Пароли не совпадают.");
    run(async () => {
      const session = await request(register ? "register" : "login","POST",{name:el("name").value.trim(),password});
      el("form").reset();
      token = session.token;
      profile(session);
      info(register ? "Аккаунт создан. Вы вошли в Starlight." : "Вы вошли в Starlight.");
      el("copy").focus();
    });
  };
  el("copy").onclick = async () => {
    try { await navigator.clipboard.writeText(el("id").value); info("ID скопирован."); }
    catch { el("id").select(); info("Скопируйте выделенный ID."); }
  };
  el("logout").onclick = () => run(async () => {
    const old = token;
    profile(null);
    try { await request("logout","POST",undefined,old); info("Вы вышли из аккаунта."); }
    catch { info("Вы вышли на этом устройстве. Сервер не подтвердил завершение сессии."); }
  });
})();
