'use strict';
const $=id=>document.getElementById(id);
let settings={wallet:'',enabled:false}, tracking=false, timer;
const sessionId=typeof crypto.randomUUID==='function'?crypto.randomUUID():Array.from(crypto.getRandomValues(new Uint8Array(16)),v=>v.toString(16).padStart(2,'0')).join('');
const notice=t=>{$('notice').textContent=t};
async function request(path,method='GET',body){
 const res=await fetch(path,{method,credentials:'same-origin',headers:{'Content-Type':'application/json'},...(body?{body:JSON.stringify(body)}:{})});
 if(!res.ok)throw new Error('HTTP '+res.status);
 return res.json();
}
// One visible coin selector. Each launch opens the reviewed upstream miner, never starts mining silently.
const browserCoins={
 qtc:{ticker:'QTC',symbol:'Q',name:'Quantus',url:'https://quantusminer.com/mine.html',walletUrl:'https://www.quantus.com/wallet',info:'Quantus: ранее проверен на реальном устройстве.'},
 cpay:{ticker:'CPAY',symbol:'C',name:'Cryptix',url:'https://browserminer.cryptix-network.org/',walletUrl:'https://wallet.cryptix-network.org/',wallet:'cryptix:qq9dhzunkanvg3c6f98x0e2c76xs9z40u3qunk3kuy5knld4ktyjgj3nax9z8',info:'Cryptix: внешний майнер; live shares ещё не проверены.'},
 trai:{ticker:'TRAI',symbol:'T',name:'Tenrai',url:'https://miner.tenrai-technologies.org/',walletUrl:'https://tenrai-technologies.org/wallet/',wallet:'trai1qyq44gxlpp0wv2wehu3ld83j8r68l97anqj9n9w69pdeq8zcm06m2q6v6s0n0nc0dstq5kqv0k',info:'Tenrai: внешний майнер; добыча и цена не подтверждены.'}
};
let browserCoin='qtc';
const coin=()=>browserCoins[browserCoin];
const own=()=>$('ownRecipient').checked;
const validQtc=w=>/^qz[1-9A-HJ-NP-Za-km-z]{35,70}$/.test(w);
const validCoin=w=>browserCoin==='qtc'?validQtc(w):browserCoin==='cpay'?/^cryptix:[a-z0-9]{40,100}$/.test(w):/^trai1[ac-hj-np-z02-9]{20,170}$/.test(w);
const sharedAddress=()=>browserCoin==='qtc'?settings.wallet:coin().wallet;
const sharedEnabled=()=>browserCoin!=='qtc'||settings.enabled;
const payout=()=>own()?$('ownWallet').value.trim():sharedAddress();
const canStart=()=>validCoin(payout()||'')&&(own()||sharedEnabled())&&$('consent').checked;
function render(){
 const c=coin(),address=sharedAddress();
 $('wallet').textContent=address||'Не настроен';$('status').textContent=sharedEnabled()&&address?'Кошелёк '+c.ticker+' готов':'Кампания недоступна — выбери свой кошелёк';
 $('copyWallet').disabled=!address;$('campaignAddress').hidden=own();$('ownAddress').hidden=!own();
 $('coinOrb').textContent=c.symbol;$('coinInfo').textContent=c.info;$('browserWalletHelp').href=c.walletUrl;
 for(const b of document.querySelectorAll('.coin-choice')){const active=b.dataset.coin===browserCoin;b.classList.toggle('selected',active);b.setAttribute('aria-pressed',String(active));}
 const ok=canStart();$('start').textContent='▶ ПУСК '+c.ticker;$('start').setAttribute('aria-disabled',String(!ok));$('start').classList.toggle('is-disabled',!ok);if(ok)$('start').href=c.url;else $('start').removeAttribute('href');
 $('launchHint').textContent=!validCoin(payout()||'')?'Проверь публичный адрес '+c.ticker+'.':!own()&&!sharedEnabled()?'Кампания закрыта. Можно использовать свой кошелёк.':!$('consent').checked?'Поставь галочку, чтобы открыть '+c.name+'.':'Готово. ПУСК откроет '+c.name+'; нажми Start в нём.';
}
for(const b of document.querySelectorAll('.coin-choice'))b.onclick=()=>{browserCoin=b.dataset.coin;$('ownWallet').value='';$('campaignRecipient').checked=true;$('consent').checked=false;render()};
async function load(){
 try{settings=await request('/api/campaign');render()}
 catch{settings={wallet:'',enabled:false};$('ownRecipient').checked=true;$('consent').checked=false;render();notice('Общий кошелёк недоступен. Можно использовать свой адрес.')}
}
async function copy(t){try{await navigator.clipboard.writeText(t);notice('Скопировано')}catch{notice('Выдели и скопируй текст вручную')}}
async function admin(){
 $('private').hidden=true;
 $('adminStatus').textContent='Проверка доступа…';
 try{
  const d=await request('/api/control');
  $('adminStatus').textContent='Доступ администратора подтверждён';
  $('private').hidden=false;
  $('address').value=d.settings.wallet;
  $('enabled').checked=d.settings.enabled;
  $('visits').textContent=d.totals.visits;
  $('online').textContent=d.online;
  $('clicks').textContent=d.totals.clicks;
  $('share').textContent=location.origin+'/';
  $('pool').href=d.settings.wallet?'https://quantusminer.com/network?address='+encodeURIComponent(d.settings.wallet):'https://quantusminer.com/';
  renderSessions(d); void refreshPool(); void refreshCpay(); void refreshTrai();
  $('history').replaceChildren();
  for(const item of d.history){const tr=document.createElement('tr');for(const v of [String(item.day).slice(0,10),item.visits,item.clicks]){const td=document.createElement('td');td.textContent=v;tr.append(td)}$('history').append(tr)}
 }catch(e){$('adminStatus').textContent='Войди через аккаунт владельца Hatchable. '+e.message;}
}
function route(){const a=location.hash==='#admin',b=location.hash==='#browser';$('join').hidden=a;$('admin').hidden=!a;$('homeScreen').hidden=b;$('browserScreen').hidden=!b;if(a)admin();else if(b){load();render()}window.scrollTo(0,0)}
$('joinNav').onclick=()=>location.hash='#join';
$('adminNav').onclick=()=>location.hash='#admin';
window.addEventListener('hashchange',route);
$('consent').onchange=render;
for(const id of ['ownRecipient','campaignRecipient'])$(id).onchange=()=>{$('consent').checked=false;render()};
$('ownWallet').oninput=()=>{$('consent').checked=false;render()};
$('copyOwn').onclick=()=>copy($('ownWallet').value.trim());
$('copyWallet').onclick=()=>copy(sharedAddress());
$('copyShare').onclick=()=>copy(location.origin+'/');
$('start').onclick=e=>{
 if(!canStart()){e.preventDefault();render();return}
 // Real anchor navigates on the click; no asynchronous popup or hidden start.
 const address=payout();
 if(navigator.clipboard)navigator.clipboard.writeText(address).then(()=>{$('launchHint').textContent='Адрес скопирован. Вставь его в майнер и нажми Start mining.'}).catch(()=>{$('launchHint').textContent='Копирование запрещено браузером. Скопируй адрес вручную.'});
 else $('launchHint').textContent='Скопируй адрес вручную.';
 if(!own()&&browserCoin==='qtc')request('/api/activity','POST',{action:'click'}).catch(()=>{});
};
async function pulse(){if(!tracking)return;try{await request('/api/activity','POST',{action:'presence',id:sessionId,label:$('deviceLabel').value});$('presenceStatus').textContent='Вкладка передаёт статус, не статус майнинга'}catch{$('presenceStatus').textContent='Не удалось передать статус'}}
$('presence').onclick=async()=>{tracking=!tracking;$('presence').textContent=tracking?'Отключить статус':'Поделиться статусом вкладки';if(tracking){await pulse();if(tracking)timer=setInterval(pulse,45000)}else{clearInterval(timer);$('presenceStatus').textContent='Не подключено';try{await request('/api/activity','POST',{action:'leave',id:sessionId})}catch{notice('Статус исчезнет по тайм-ауту')}}};
$('save').onclick=async()=>{
 const wallet=$('address').value.trim(),enabled=$('enabled').checked;
 if(wallet&&!/^qz[1-9A-HJ-NP-Za-km-z]{35,70}$/.test(wallet)||enabled&&!wallet){notice('Проверь формат публичного адреса qz…');return}
 try{await request('/api/control','PUT',{wallet,enabled});notice('Настройки сохранены. Проверь адрес в кошельке.');await admin()}catch{notice('Не удалось сохранить')}
};
$('refresh').onclick=admin;
route();
if(location.hash!=='#admin')request('/api/activity','POST',{action:'visit'}).catch(()=>console.debug('Счётчик недоступен'));
let poolBusy=false;
async function refreshPool(){
 if(poolBusy||location.hash!=='#admin'||$('private').hidden)return;
 poolBusy=true;
 try{
  const d=await request('/api/pool-balance');
  if(location.hash!=='#admin'||$('private').hidden)return;
  if(d.address!==$('address').value.trim())throw Error('Адрес изменён');
  const q=n=>Number(n).toLocaleString('ru-RU',{maximumFractionDigits:12});
  $('pending').textContent=q(d.pending);$('flight').textContent=q(d.flight);$('paid').textContent=q(d.paid);$('shares').textContent=q(d.shares);
  $('poolRate').textContent=q(Math.round(d.hashrate*100)/100);
  $('poolStatus').textContent='API Quantus · обновлено '+new Date(d.observed).toLocaleTimeString('ru-RU');
  $('progressLabel').textContent='До порога выплаты: '+q(Math.max(0,d.payoutMinimum-d.pending))+' QTC';
  $('payoutProgress').hidden=false;$('payoutProgress').value=Math.min(1,d.pending/d.payoutMinimum);renderPayout('qtc',d.pending,d.payoutMinimum,d.paid,d.flight);
  renderMonitor(d);
  $('payoutCount').textContent='Записей выплат в ответе пула: '+d.payoutCount+' · воркеров: '+d.workerCount+(d.workerCount>d.workers.length?' (выборка ограничена)':'');
 }catch(e){renderPayout('qtc');for(const id of ['pending','flight','paid','shares','poolRate','activeWorkers','totalWorkers','knownWorkers','totalQtc'])$(id).textContent='—';monitorData=null;$('poolWorkers').replaceChildren();$('liveTime').textContent='Пул недоступен';$('payoutProgress').hidden=true;$('progressLabel').textContent='До порога выплаты: —';$('payoutCount').textContent='';$('poolStatus').textContent='Данные пула недоступны; не означает нулевой баланс.'}
 finally{poolBusy=false}
}
$('refreshPool').onclick=refreshPool;
setInterval(refreshPool,30000);
let monitorData=null;
const fmt=(n,d=4)=>Number(n).toLocaleString('ru-RU',{maximumFractionDigits:d});
const dateText=t=>t&&Number.isFinite(new Date(t).getTime())?new Date(t).toLocaleString('ru-RU'):'—';
function cell(row,value,klass){const td=document.createElement('td');td.textContent=value;if(klass)td.className=klass;row.append(td);return td}
function emptyRow(body,span,message){const tr=document.createElement('tr');cell(tr,message).colSpan=span;body.append(tr)}
function renderSessions(d){
 $('online').textContent=d.online;$('visits').textContent=d.totals.visits;$('clicks').textContent=d.totals.clicks;
 const body=$('sessionRows');body.replaceChildren();
 for(const s of d.sessions||[]){const tr=document.createElement('tr');cell(tr,(s.label||'Анонимная вкладка')+' · '+String(s.id).slice(0,8));cell(tr,s.online?'● Онлайн':s.left_at?'Отключена':'Нет сигнала',s.online?'good':'muted');cell(tr,dateText(s.first_seen));cell(tr,dateText(s.seen_at));cell(tr,dateText(s.left_at));body.append(tr)}
 if(!body.children.length)emptyRow(body,5,'Пока нет добровольных сигналов.');
}
async function refreshSessions(){if(location.hash!=='#admin'||$('private').hidden)return;try{const d=await request('/api/control');if(location.hash==='#admin')renderSessions(d)}catch{ $('online').textContent='—';$('sessionRows').replaceChildren();emptyRow($('sessionRows'),5,'Не удалось обновить сессии.');}}
function renderWorkers(){
 if(!monitorData)return;const d=monitorData, body=$('poolWorkers');body.replaceChildren();
 const key=w=>JSON.stringify([w.name,w.client]);const known=new Map((d.known||[]).map(w=>[key(w),w]));const current=new Set(d.workers.map(key));const rows=[...d.workers.map(w=>({...w,present:true,first:known.get(key(w))?.first_seen})),...(d.known||[]).filter(w=>!current.has(key(w))).map(w=>({...w,present:false,first:w.first_seen,lastSeen:new Date(w.last_share).getTime()/1000}))];
 const search=$('workerSearch').value.toLowerCase();rows.sort((a,b)=>Number(b.present)-Number(a.present)||b.hashrate-a.hashrate);
 for(const w of rows){if(!(w.name+' '+w.client).toLowerCase().includes(search))continue;const tr=document.createElement('tr'),name=cell(tr,w.name||'Без имени');const sub=document.createElement('small');sub.textContent=w.client;sub.className='worker-client';name.append(sub);
 const active=w.present&&w.hashrate>0&&Date.now()/1000-w.lastSeen<=300;cell(tr,active?'● Активен':w.present?'○ Нет свежей работы':'В истории',active?'good':'muted');cell(tr,w.present?fmt(w.hashrate,6):'—');cell(tr,fmt(w.shares,0));cell(tr,w.present&&d.hashrate>0?fmt(100*w.hashrate/d.hashrate,1)+'%':'—');cell(tr,dateText(w.first));cell(tr,w.lastSeen>0?dateText(w.lastSeen*1000):'—');cell(tr,'Не раскрывается','muted');body.append(tr)}
 if(!body.children.length)emptyRow(body,8,'Нет воркеров по этому фильтру.');
}
function drawChart(samples){
 const box=$('rateChart');box.replaceChildren();$('sampleCount').textContent=samples.length+' снимков';
 if(samples.length<2){box.textContent='График появится после второго снимка.';return}
 const ns='http://www.w3.org/2000/svg',svg=document.createElementNS(ns,'svg');svg.setAttribute('viewBox','0 0 760 220');svg.setAttribute('preserveAspectRatio','xMidYMid meet');
 function el(tag,attrs,txt){const e=document.createElementNS(ns,tag);for(const [k,v] of Object.entries(attrs))e.setAttribute(k,v);if(txt)e.textContent=txt;svg.append(e);return e}
 const max=Math.max(...samples.map(s=>Number(s.hashrate)),0.000001),start=Date.now()-86400000,end=Date.now();
 for(let i=0;i<5;i++){const y=12+i*45;el('line',{x1:76,x2:748,y1:y,y2:y,stroke:'#302640'});el('text',{x:4,y:y+4,fill:'#b8aaca','font-size':11},fmt(max*(1-i/4),4))}
 const points=samples.map(s=>[76+672*Math.max(0,Math.min(1,(new Date(s.observed_at).getTime()-start)/(end-start))),192-180*Number(s.hashrate)/max]);
 let segment=[];const paint=()=>{if(segment.length>1)el('polyline',{points:segment.map(p=>p.join(',')).join(' '),fill:'none',stroke:'#c19aff','stroke-width':2.5,'stroke-linejoin':'round'});else if(segment.length)el('circle',{cx:segment[0][0],cy:segment[0][1],r:3,fill:'#c19aff'});segment=[]};
 points.forEach((pt,i)=>{if(i&&new Date(samples[i].observed_at)-new Date(samples[i-1].observed_at)>3900000)paint();segment.push(pt)});paint();
 for(let i=0;i<5;i++)el('text',{x:76+i*168,y:215,fill:'#b8aaca','font-size':11,'text-anchor':i===4?'end':i===0?'start':'middle'},new Date(start+i*21600000).toLocaleTimeString('ru-RU',{hour:'2-digit',minute:'2-digit'}));box.append(svg)
}
function renderMonitor(d){
 monitorData=d;$('liveTime').textContent='Пул · '+new Date(d.observed).toLocaleTimeString('ru-RU');$('activeWorkers').textContent=d.active;$('totalWorkers').textContent=d.workerCount;$('knownWorkers').textContent=d.historyError?'—':d.known.length;$('totalQtc').textContent=fmt(d.pending+d.flight+d.paid,12);
 $('chartNote').textContent=d.historyError?'История недоступна, текущие данные пула показаны.':'Реальные снимки пула · MH/s · обновление каждые 30 сек в кабинете и ежечасно в фоне. Пробелы означают отсутствие наблюдений.';
 drawChart(d.history||[]);renderWorkers();
 const events=[];for(const w of d.workers){if(w.lastSeen>0)events.push({t:w.lastSeen*1000,label:w.name,text:'Последний принятый share (по времени пула)'})}for(const w of d.known||[])events.push({t:new Date(w.first_seen).getTime(),label:w.name,text:'Первое наблюдение воркера'});events.sort((a,b)=>b.t-a.t);const feed=$('eventFeed');feed.replaceChildren();for(const e of events.slice(0,20)){const div=document.createElement('div'),b=document.createElement('b'),s=document.createElement('span'),time=document.createElement('time');b.textContent=e.label;s.textContent=e.text;time.textContent=dateText(e.t);div.append(b,s,time);feed.append(div)}if(!feed.children.length)feed.textContent='Нет данных об активности.';
}
$('workerSearch').addEventListener('input',renderWorkers);
$('refreshAll').onclick=()=>{refreshPool();refreshSessions()};
setInterval(refreshSessions,30000);
let cpayBusy=false;
async function refreshCpay(){
 if(cpayBusy||location.hash!=='#admin'||$('private').hidden)return;
 cpayBusy=true;
 try{const d=await request('/api/cpay-balance');if(location.hash!=='#admin')return;
 const fmt=(n,d=8)=>Number(n).toLocaleString('ru-RU',{maximumFractionDigits:d});
 renderPayout('cpay',d.pending,25,d.paid);$('cpayPending').textContent=fmt(d.pending);$('cpayPaid').textContent=fmt(d.paid);$('cpayToday').textContent=fmt(d.todayPaid);$('cpayRate').textContent=fmt(d.hashrate/1e6,2);
 $('cpayStatus').textContent='Cryptix PPLNS · '+new Date(d.observed).toLocaleString('ru-RU')+' · подтверждённые блоки по API: '+d.confirmedBlocks;
 const body=$('cpayWorkers');body.replaceChildren();for(const w of d.workers){const row=document.createElement('tr');for(const v of [w.name,fmt(w.hashrate/1e6,3),fmt(w.sharesPerSecond,4)]){const td=document.createElement('td');td.textContent=v;row.append(td)}body.append(row)}
 }catch{renderPayout('cpay');for(const id of ['cpayPending','cpayPaid','cpayToday','cpayRate'])$(id).textContent='—';$('cpayWorkers').replaceChildren();$('cpayStatus').textContent='Пул не вернул свежие данные. Баланс неизвестен.'}finally{cpayBusy=false}
}
$('refreshCpay').onclick=refreshCpay;
setInterval(refreshCpay,30000);
function renderPayout(id,pending,min,paid,flight=0){
 const bar=$(id+'PayBar'),amount=$(id+'PayAmount'),state=$(id+'PayState'),paidLabel=$(id+'PayPaid');
 const coin=id.toUpperCase(),n=v=>Number(v).toLocaleString('ru-RU',{maximumFractionDigits:12});
 const known=Number.isFinite(pending)&&pending>=0&&Number.isFinite(min)&&min>0;
 bar.hidden=!known;amount.textContent=known?n(pending)+' / '+n(min)+' '+coin:'—';
 paidLabel.textContent='Выплачено: '+(Number.isFinite(paid)?n(paid)+' '+coin:'—');
 if(!known){bar.value=0;state.textContent='Нет подтверждённых данных';return}
 bar.value=Math.min(1,pending/min);
 state.textContent=(pending>=min?'100% · порог достигнут, ожидаем обработку':(pending/min*100).toLocaleString('ru-RU',{maximumFractionDigits:2})+'% · осталось '+n(Math.max(0,min-pending))+' '+coin)+(flight>0?' · в отправке '+n(flight)+' '+coin:'');
}
let traiBusy=false;
async function refreshTrai(){
 if(traiBusy||location.hash!=='#admin'||$('private').hidden)return;
 traiBusy=true;try{const d=await request('/api/trai-payout');if(location.hash!=='#admin')return;
 // No assumed units or default thresholds when pool metadata cannot be verified.
 $('traiPolicy').textContent=Number.isFinite(d.minimum)?d.minimum.toLocaleString('ru-RU')+' TRAI · цикл '+d.interval+' мин'+(d.enabled?'':' · выплаты отключены'):'Порог и цикл неизвестны';
 if(d.status==='ok'){renderPayout('trai',d.pending,d.minimum,d.paid);if(!d.enabled)$('traiPayState').textContent+=' · выплаты отключены пулом';}
 else{renderPayout('trai');$('traiPayState').textContent=d.status==='not_found'?'Адрес ещё не зарегистрирован в пуле':'Баланс пула недоступен';}
 }catch{renderPayout('trai');$('traiPayState').textContent='Пул недоступен: баланс и порог неизвестны'}finally{traiBusy=false}
}
setInterval(refreshTrai,60000);