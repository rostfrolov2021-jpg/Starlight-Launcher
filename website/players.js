"use strict";
function playerPanel(request) {
  const get = name => document.getElementById("staff-"+name);
  const section = document.getElementById("players"), rewards = document.getElementById("rewards");
  const types = {ban:"Блокировка",unban:"Разблокировка",kick:"Кик",rename:"Смена ника",reset:"Код сброса",
    password:"Пароль изменён",rubies:"Рубины",common:"Полярная ночь",epic:"Королевский",legend:"Звездопад"};
  const recipient = "Найдите игрока по ID в разделе «Игроки».";
  const buttons = [...section.querySelectorAll("button"),...rewards.querySelectorAll("button")];
  let current=null, generation=0, pending=false, hideTimer=0;
  function hideCode(){
    clearTimeout(hideTimer);
    get("secret").value="";
    get("secret-box").hidden=true;
  }
  function busy(value){
    pending=value;
    for(const element of buttons) element.disabled=value;
    get("id").disabled=value;
  }
  function clear(){
    current=null;
    hideCode();
    get("record").hidden=get("reward").hidden=true;
    for(const id of ["status","result","inventory","name","key","state","reason","balance","log"]) get(id).textContent="";
    get("recipient").textContent=recipient;
    get("audit").open=false;
    for(const id of ["moderate","profile","reward"]) get(id).reset();
  }
  function show(visible){
    generation++;
    busy(false);clear();get("find").reset();
    section.hidden=rewards.hidden=get("link").hidden=get("gifts").hidden=!visible;
  }
  function render(player) {
    current=player;
    get("record").hidden=get("reward").hidden=false;
    get("name").textContent=player.name;
    get("key").textContent=player.id;
    get("state").textContent=player.blocked ? "Заблокирован" : player.online ? "В сети" : "Не в сети";
    const until=player.until ? "до "+new Date(player.until).toLocaleString("ru-RU") : "бессрочно";
    get("reason").textContent=player.blocked ? until+" · "+player.reason : "Доступ открыт";
    get("balance").textContent=player.balance;
    get("ban").hidden=get("kick").hidden=get("reset").hidden=player.blocked;
    get("unban").hidden=!player.blocked;
    get("recipient").textContent=player.name+"  ·  ID "+player.id;
    const b=player.benefits;
    get("inventory").textContent="Рубины × "+player.balance+"   ·   Полярная ночь × "+b.common+
      "   ·   Королевский × "+b.epic+"   ·   Звездопад × "+b.legend;
    const list=get("log");
    list.replaceChildren();
    if(!player.history.length) list.textContent="Действий пока нет.";
    for(const item of player.history){
      const row=document.createElement("p");
      row.textContent=[new Date(item.at).toLocaleString("ru-RU"), types[item.action],item.detail].join("   ·   ");
      list.append(row);
    }
  }
  get("id").oninput=()=>{if(!pending)clear();};
  get("find").onsubmit=async event=>{
    event.preventDefault();
    if(pending || section.hidden)return;
    const id=get("id").value.trim();
    const turn=++generation;
    clear();busy(true);
    get("status").textContent="Ищем игрока…";
    try {
      const player=await request("player",{id});
      if(turn!==generation)return;
      render(player);get("status").textContent="";
    }catch(error){if(turn===generation)get("status").textContent=error.message;}
    finally {if(turn===generation)busy(false);}
  };
  get("hide").onclick=hideCode;
  get("secret").onclick=()=>get("secret").select();
  async function submit(event) {
    event.preventDefault();
    if(!current || pending || section.hidden)return;
    const gift=event.currentTarget===get("reward");
    const action=gift ? get("kind").value : event.submitter?.value;
    if(!Object.hasOwn(types,action))return;
    const status=get(gift?"result":"status");
    const reason=[get("category").value,get("note").value.trim()].filter(Boolean).join(" · ");
    const hours=get("hours");
    const value=gift?get("amount").value.trim():action==="rename"?get("nick").value.trim():"";
    if(action==="rename" && !/^[A-Za-z0-9_]{3,24}$/.test(value)){
      status.textContent="Проверьте новый ник.";return;
    }
    if((action==="ban" || action==="kick") && reason.length<3){status.textContent="Укажите причину.";return;}
    const explanation={
      ban:hours.selectedOptions[0].textContent+" · "+reason+"\nВсе сеансы игрока завершатся.",
      kick:reason+"\nПотребуется войти снова на всех устройствах.",
      unban:"Игрок сможет снова войти в Starlight.",
      rename:"Новый ник — "+value+". Игроку потребуется войти снова.",
      reset:"Получить одноразовый код для владельца аккаунта? Предыдущий код перестанет работать."
    };
    if(!confirm(types[action]+" · "+current.name+"\nID "+current.id+"\n\n"+
        (gift?"Добавить "+value+" к текущему количеству?":explanation[action])))return;
    const turn=++generation;
    busy(true);hideCode();
    get("result").textContent=get("status").textContent="";
    status.textContent="Сохраняем…";
    try{
      const data=await request("action",{id:current.id,revision:current.revision,action,value,
        reason:action==="kick"||action==="ban"?reason:"",hours:action==="ban"?Number(hours.value):0,requestId:crypto.randomUUID()});
      if(turn!==generation)return;
      render(data.player);
      status.textContent=types[action]+" · "+current.name+" · "+(gift?"Начислено "+value:"Готово");
      if(data.resetCode){
        get("secret").value=data.resetCode;
        get("secret-box").hidden=false;
        hideTimer=setTimeout(hideCode,900000);
      }
      if(gift)get("amount").value="1";
      get("note").value=get("nick").value="";
    }catch(error){if(turn===generation)status.textContent=error.message;}
    finally{if(turn===generation)busy(false);}
  }
  get("reward").onsubmit=get("moderate").onsubmit=get("profile").onsubmit=submit;
  return {show,section};
}
