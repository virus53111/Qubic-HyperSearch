// Read-only CPAY PPLNS statistics for the owner's configured public campaign address.
export const access='admin';export const methods=['GET'];
const address='cryptix:qq9dhzunkanvg3c6f98x0e2c76xs9z40u3qunk3kuy5knld4ktyjgj3nax9z8';
export default async function(req,res){
 try{
 const r=await fetch('https://s2.cryptix-network.org/api/pools/cryptix_group/miners/'+encodeURIComponent(address),{timeout_ms:6500});
 if(!r.ok)throw Error('Pool HTTP '+r.status);const d=await r.json();
 const num=v=>{if(typeof v!=='number'||!Number.isFinite(v)||v<0||v>1e24)throw Error('Invalid pool value');return v};
 const t=Date.parse(d.performance?.created),age=Date.now()-t;
 if(!Number.isFinite(t)||age< -60000||age>600000)throw Error('Stale pool data');
 const workers=Object.entries(d.performance.workers||{}).slice(0,200).map(([name,v])=>({name:name||'Без имени',hashrate:num(v.hashrate),sharesPerSecond:num(v.sharesPerSecond)}));
 return res.json({address,pending:num(d.pendingBalance),paid:num(d.totalPaid),todayPaid:num(d.todayPaid),confirmedBlocks:num(d.totalConfirmedBlocks),hashrate:workers.reduce((s,w)=>s+w.hashrate,0),workers,observed:new Date(t).toISOString()});
 }catch{return res.status(503).json({error:'Нет подтверждённых свежих данных CPAY'});}
}