// Execute the published Apps Script source with an isolated outbox. No live credentials or recipients.
const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const vm = require('node:vm');
const settings = new Map([['STARLIGHT_MAIL_KEY',crypto.randomBytes(32).toString('hex')]]);
const outbox = [];
const hmac = (message,key)=>crypto.createHmac('sha256',key).update(message).digest();
const receive = vm.runInNewContext(fs.readFileSync('deploy/StarlightMail.gs','utf8')+'\ndoPost',{
  ContentService:{createTextOutput:text=>text},
  PropertiesService:{getScriptProperties:()=>({
    getProperty:key=>settings.get(key),setProperty:(key,value)=>settings.set(key,value)
  })},
  LockService:{getScriptLock:()=>({tryLock:()=>true,releaseLock(){}})},
  Utilities:{base64Encode:bytes=>bytes.toString('base64'),computeHmacSha256Signature:hmac},
  MailApp:{getRemainingDailyQuota:()=>100,sendEmail:msg=>outbox.push(msg)}
});
function sign(overrides={}){
  const p={ts:Date.now(),nonce:crypto.randomBytes(16).toString('hex').toUpperCase(),
    email:'player@example.org',purpose:'login',code:'012345',...overrides};
  p.mac=hmac([p.ts,p.nonce,p.email,p.purpose,p.code].join('|'),settings.get('STARLIGHT_MAIL_KEY')).toString('base64');
  return p;
}
function send(p){
  const contents=JSON.stringify(p);
  return receive({contentLength:Buffer.byteLength(contents),postData:{contents}});
}
const p=sign();
assert.equal(send({...p,email:'changed@example.org'}),'denied');
assert.equal(send(sign({ts:Date.now()-130000})),'denied');
assert.equal(send(sign({email:'one@example.org,two@example.org'})),'denied');
assert.equal(send(sign({purpose:'other'})),'denied');
assert.equal(send(p),'ok');
assert.equal(send(p),'denied');
assert.equal(send(sign({purpose:'reset'})),'ok');
assert.equal(send(sign({purpose:'link'})),'ok');
assert.equal(outbox.length,3);
assert.ok(outbox.every(m=>m.to===p.email && m.body.includes('012345')));
console.log('PASS Apps Script signature, replay, expiry, recipient and purposes');
