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
    el("lost").hidden=el("forgot").hidden=create;
    el("repeat-label").hidden = !create;
    el("repeat").disabled = !create;
    el("repeat").required = create;
    el("pass").minLength = create ? 12 : 1;
    el("pass").autocomplete = create ? "new-password" : "current-password";
    el("pass").value = el("repeat").value = "";
    info("");
  }
  let activeProfile=null, linking=false, checking=false;
  function clearMail(){
    el("mail").hidden=true;
    el("mail").reset();
    el("email").readOnly=false;
    for(const field of ["current","digits","next","next-again"]) el(field).value="";
  }
  function profile(user) {
    clearMail();
    activeProfile=user;
    el("link").hidden=!user || user.canGrant!==false || !!user.emailLinked;
    el("linked").hidden=!user?.emailLinked;
    el("recovery").hidden=true;
    el("recovery").reset();
    el("pair").hidden = true;
    el("form").hidden = !!user;
    el("profile").hidden = !user;
    el("id").value = user?.id || "";
    el("open").textContent = user?.name || "Войти";
    if (user) el("title").textContent = user.name;
    else { token = ""; clearPanel(); mode(false); }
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
      if (bearer && bearer===token) profile(null);
      if(path==="../promos/pair") throw new Error("Код недействителен. Получите новый код в лаунчере.");
      throw new Error(bearer ? "Сессия истекла. Войдите снова." : "Проверьте ник и пароль.");
    }
    if(res.status===403 && (path.startsWith("../promos/") || path.startsWith("../admin/"))) {
      if(bearer===token) clearPanel();
      throw new Error("Доступ к панели закрыт.");
    }
    if (res.status === 429) throw new Error("Много попыток. Подождите минуту.");
    if (!res.ok) throw new Error((await res.json().catch(() => null))?.error || "Сервис временно недоступен.");
    return res.status === 204 || res.status === 202 ? null : res.json();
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
    if(limited) { info("Вход через лаунчер. Доступ к управлению игроками и промокодами."); update(); }
    else if (token) run(async () => { const me=await request("me","GET",null,token); profile(me); await authorize(me); info(""); });
    else el("name").focus();
  };
  el("close").onclick = () => dialog.close();
  dialog.onclose = () => { el("secret").value=""; if(!el("mail").hidden) profile(activeProfile); if(!token) profile(null); el("pass").value = el("repeat").value = ""; if (!busy) info(""); };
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
      const me=await request("me","GET",null,token);
      profile(me);
      await authorize(me);
      if(!token)return;
      info(register ? "Аккаунт создан. Вы вошли в Starlight." : "Вы вошли в Starlight.");
      el("copy").focus();
    });
  };
  function mailStep(second){
    checking=second;
    el("verify").hidden=el("resend").hidden=!second;
    el("change").hidden=linking || !second;
    el("email").readOnly=second;
    el("current-label").hidden=!linking || second;
    el("current").required=linking && !second;
    el("digits").required=second;
    el("next").required=el("next-again").required=second && !linking;
    el("send").textContent=second?(linking?"Привязать почту":"Сменить пароль"):"Получить код";
    el("mail-tip").textContent=second?"Код действует 10 минут. Проверьте папку «Спам». Новый код можно запросить через минуту.":
      linking?"Введите пароль Starlight и адрес, на который будут приходить коды. Один адрес можно привязать к одному аккаунту.":
      "Укажите почту, которую ранее привязали к аккаунту Starlight. Если почта не привязана, обратитесь к администратору.";
    (second?el("digits"):el("email")).focus();
  }
  function openMail(link){
    linking=link;
    clearMail();
    el("pass").value="";
    el("form").hidden=el("profile").hidden=true;
    el("mail").hidden=false;
    el("title").textContent=link?"Привязать почту":"Забыли пароль?";
    info(""); mailStep(false);
  }
  el("lost").onclick=()=>openMail(false);
  el("link").onclick=()=>openMail(true);
  el("resend").onclick=()=>{const email=el("email").value;openMail(linking);el("email").value=email;};
  el("cancel").onclick=()=>{profile(activeProfile);info("");};
  el("mail").onsubmit=event=>{
    event.preventDefault();
    const email=el("email").value.trim(), purpose=linking?"link":"reset";
    const args={email,purpose};
    if(checking){
      args.code=el("digits").value.trim();
      if(!linking){
        args.password=el("next").value;
        if(args.password!==el("next-again").value)return info("Пароли не совпадают.");
      }
    } else if(linking) args.password=el("current").value;
    const wasChecking=checking, account=activeProfile;
    run(async()=>{
      await request("mail/"+(wasChecking?"verify":"request"),"POST",args,linking?token:undefined);
      if(account!==activeProfile || el("mail").hidden)return;
      if(!wasChecking){
        el("current").value="";
        mailStep(true);
        info(linking?"Если адрес свободен, на него придёт код.":"Если почта привязана, на неё придёт код.");
      }else if(linking){
        profile({...account,emailLinked:true});info("Почта привязана.");
      }else{
        profile(null);info("Пароль изменён. Войдите с новым паролем.");
      }
    });
  };
  el("forgot").onclick=()=>{
    profile(null);
    el("title").textContent="Смена пароля Starlight";
    el("form").hidden=true;
    el("recovery").hidden=false;
    el("reset-id").focus();
  };
  el("back").onclick=()=>profile(null);
  el("recovery").onsubmit=event=>{
    event.preventDefault();
    const id=el("reset-id").value.trim(),code=el("reset-code").value.trim(),password=el("new").value;
    if(password!==el("new-again").value)return info("Пароли не совпадают.");
    run(async()=>{
      await request("reset","POST",{id,code,password});
      profile(null);
      info("Пароль изменён. Войдите с новым паролем.");
    });
  };
  el("copy").onclick = async () => {
    try { await navigator.clipboard.writeText(el("id").value); info("ID скопирован."); }
    catch { el("id").select(); info("Скопируйте выделенный ID."); }
  };
  el("logout").onclick = () => run(async () => {
    const old = token, route=limited?"../promos/close":"logout";
    profile(null);
    try { await request(route,"POST",undefined,old); info("Вы вышли из аккаунта."); }
    catch { info("Вы вышли на этом устройстве. Сервер не подтвердил завершение сессии."); }
  });
  const byId=id=>document.getElementById("promo-"+id);
  const panel=document.getElementById("promos");
  const create=byId("create"), fields=create.elements;
  let limited=false, timer=0, pending=false;
  const players=playerPanel((action,body)=>request("../admin/"+action,"POST",body,token));
  const destination=()=>limited?players.section:panel;
  function clearPanel(){
    clearTimeout(timer); timer=0;
    players.show(false);
    panel.hidden=byId("top").hidden=el("manage").hidden=true;
    byId("items").replaceChildren();
    byId("status").textContent="";
    create.reset(); rewardType();
    limited=false;
  }
  function rewardType(){
    const kind=fields.kind.value;
    const amount=fields.amount;
    amount.disabled=!["discount","rubies"].includes(kind);
    amount.max=kind==="discount"?"100":"1000000";
    byId("unit").textContent=amount.disabled?"Сундуков":kind==="discount"?"Скидка, %":"Рубинов";
    amount.value=amount.disabled?"1":kind==="discount"?"10":"3";
  }
  fields.kind.onchange=rewardType;
  function showCodes(items){
    const target=byId("items");
    target.replaceChildren();
    if(!items.length) target.textContent="Промокодов пока нет. Создайте первый выше.";
    const labels={common:"Полярная ночь",epic:"Королевский",legend:"Звездопад"};
    for(const item of items){
      const row=document.createElement("div");
      row.className="promo-line";
      const description=document.createElement("div"), controls=document.createElement("div");
      const title=document.createElement("strong"), details=document.createElement("small");
      const reward=item.kind==="rubies"?"Рубины × "+item.amount:item.kind==="discount"?"Скидка "+item.amount+"%":labels[item.kind];
      title.textContent=item.code;
      details.textContent=reward+" · "+new Date(item.created).toLocaleDateString("ru-RU")+" · Активации "+item.used+" / "+(item.limit||"∞")+(item.limit && item.used>=item.limit?" · Исчерпан":"");
      description.append(title,details);
      const copy=document.createElement("button");
      copy.textContent="Копировать";
      copy.onclick=async()=>{
        try { await navigator.clipboard.writeText(item.code); byId("status").textContent="Промокод скопирован."; }
        catch { byId("status").textContent="Выделите и скопируйте код вручную."; }
      };
      const remove=document.createElement("button");
      remove.className="remove"; remove.textContent="Удалить";
      remove.onclick=()=>{
        if(confirm("Удалить «"+item.code+"»? Полученные награды сохранятся. Повторно создать этот код нельзя."))
          update("remove",{code:item.code});
      };
      controls.append(copy,remove);row.append(description,controls);target.append(row);
    }
  }
  async function update(action="list",data){
    if(!token || pending || panel.hidden) return;
    const active=token;
    pending=true;
    const status=byId("status");
    status.textContent="Обновляем список…";
    for(const b of panel.querySelectorAll("button")) b.disabled=true;
    try {
      const list=await request("../promos/"+action,data?"POST":"GET",data,active);
      if(active!==token || panel.hidden) return;
      showCodes(list);
      if(action==="create"){create.reset();rewardType();}
      status.textContent=action==="create"?"Промокод создан.":action==="remove"?"Промокод удалён.":"Всего кодов — "+list.length;
    } catch(e) {
      if(active===token && !panel.hidden) status.textContent=e.message;
    } finally {
      pending=false;
      for(const b of panel.querySelectorAll("button")) b.disabled=false;
    }
  }
  create.onsubmit=event=>{
    event.preventDefault();
    update("create",{code:fields.code.value.trim(),kind:fields.kind.value,amount:fields.amount.disabled?1:fields.amount.valueAsNumber,limit:fields.limit.valueAsNumber});
  };
  byId("refresh").onclick=()=>update();
  el("manage").onclick=()=>{dialog.close(); destination().scrollIntoView(); update();};
  async function authorize(user,paired=false){
    if(!user.canGrant && !paired) { clearPanel(); return; }
    if(!token) return;
    limited=paired;
    players.show(paired);
    byId("top").hidden=panel.hidden=el("manage").hidden=false;
    if(!timer) timer=setTimeout(()=>profile(null),paired?1200000:43200000);
    await update();
  }
  el("normal").onclick=()=>{profile(null);el("name").focus();};
  el("pair").onsubmit=event=>{
    event.preventDefault();
    const code=el("secret").value.trim();
    el("secret").value="";
    run(async()=>{
      const user=await request("../promos/pair","POST",{code});
      token=user.token; profile(user);
      await authorize(user,true);
      if(token){dialog.close();destination().scrollIntoView();}
    });
  };
  function checkHash(){
    if(location.hash!=="#panel")return;
    history.replaceState(null,"",location.pathname+location.search);
    if(token){ if(!panel.hidden) destination().scrollIntoView(); return; }
    el("title").textContent="Вход из лаунчера";
    el("pair").hidden=false; el("form").hidden=el("profile").hidden=true;
    dialog.showModal();el("secret").focus();
  }
  window.addEventListener("hashchange",checkHash);
  checkHash();
})();
