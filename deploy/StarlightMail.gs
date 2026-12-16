function doPost(e) {
  const reply = ok => ContentService.createTextOutput(ok ? 'ok' : 'denied');
  try {
    if (!e || e.contentLength > 2048) return reply(false);
    const {ts,nonce,email,purpose,code,mac} = JSON.parse(e.postData.contents);
    const names = {link:'Привязка почты',login:'Вход',reset:'Смена пароля'};
    const key = PropertiesService.getScriptProperties().getProperty('STARLIGHT_MAIL_KEY');
    if (!key || key.length < 32 || !Number.isSafeInteger(ts) || Math.abs(Date.now()-ts)>120000 ||
        ![nonce,email,purpose,code,mac].every(v=>typeof v==='string') ||
        !/^[A-F0-9]{32}$/.test(nonce) || !/^\d{6}$/.test(code) ||
        !/^(login|link|reset)$/.test(purpose) || !/^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$/.test(email) ||
        email.length>254 || mac.length!==44) return reply(false);
    const signed = [ts,nonce,email,purpose,code].join('|');
    const check = Utilities.base64Encode(Utilities.computeHmacSha256Signature(signed,key));
    let diff=0;
    for(let i=0;i<44;i++) diff |= mac.charCodeAt(i)^check.charCodeAt(i);
    if(diff) return reply(false);
    const lock=LockService.getScriptLock();
    if(!lock.tryLock(5000)) return reply(false);
    try {
      const props=PropertiesService.getScriptProperties();
      const seen=JSON.parse(props.getProperty('recent')||'[]').filter(item=>item[1]>=Date.now());
      if(seen.some(item=>item[0]===nonce) || seen.length>=100 || MailApp.getRemainingDailyQuota()<1) return reply(false);
      seen.push([nonce,ts+120000]);
      props.setProperty('recent',JSON.stringify(seen));
      MailApp.sendEmail({to:email,name:'Starlight',subject:'Starlight · '+names[purpose],
        body:names[purpose]+' в Starlight\n\nВаш одноразовый код — '+code+'\n\nКод действует 10 минут. Вводите его только в Starlight. Никому не сообщайте код. Если вы его не запрашивали, проигнорируйте письмо.'});
      return reply(true);
    } finally {lock.releaseLock();}
  } catch (_) {return reply(false);}
}
