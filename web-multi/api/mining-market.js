// Shared mining economics: only exact coin identity, fresh upstream observations; no estimated balances.
export const access='member';export const methods=['GET'];
const positive=x=>typeof x==='number'&&Number.isFinite(x)&&x>0;
const fresh=(t,seconds)=>Number.isFinite(t)&&Date.now()/1000-t>=-60&&Date.now()/1000-t<=seconds;
async function json(url){const r=await fetch(url,{timeout_ms:8000});if(!r.ok)throw Error('HTTP '+r.status);return r.json()}
export default async function(req,res){
 const coins={quantus:null,cryptix:null,tenrai:null},errors={};
 const [n,q,m,f]=await Promise.allSettled([json('https://qtcscan.com/explorer-data.json'),json('https://api.coingecko.com/api/v3/simple/price?ids=quantus&vs_currencies=eur&include_last_updated_at=true'),json('https://coin-spectrum.com/api/v1/mining.json'),json('https://coin-spectrum.com/api/v1/global.json')]);
 if(n.status==='fulfilled'&&q.status==='fulfilled'){
  const d=n.value,w=d.windows?.['1h'],p=q.value.quantus;
  if(d.schema===1&&fresh(d.updated_at,180)&&fresh(p?.last_updated_at,900)&&positive(w?.hashrate)&&positive(w?.avg_block_time)&&positive(d.reward)&&positive(p?.eur)){
   coins.quantus={networkHashrate:w.hashrate,coinsPerDay:d.reward*86400/w.avg_block_time,priceEur:p.eur,observed:new Date(Math.min(d.updated_at,p.last_updated_at)*1000).toISOString(),source:'qtcscan + CoinGecko',maxAgeSeconds:180};
  }
 }
 if(m.status==='fulfilled'&&f.status==='fulfilled'){
  const d=m.value,g=f.value,fx=g.fx?.find(x=>x.code==='EUR')?.perUsd;
  const rows=Object.values(d).find(v=>Array.isArray(v)&&v.some(x=>x&&typeof x==='object'&&'hashrate_unit' in x))||[];
  const stamp=Date.parse(d.generated_at)/1000,fxStamp=Date.parse(g.generated_at)/1000;
  if(fresh(stamp,28800)&&fresh(fxStamp,172800)&&positive(fx)){
   for(const [id,symbol,name] of [['quantus','QTC','quantus'],['cryptix','CPAY','cryptix'],['tenrai','TRAI','tenrai']]){
    if(coins[id])continue;
    const c=rows.find(x=>String(x.symbol||x.ticker||'').toUpperCase()===symbol&&String(x.name||'').toLowerCase().includes(name));
    if(c&&c.hashrate_unit==='H/s'&&positive(c.hashrate)&&positive(c.paid_to_miners_usd_day)){
     coins[id]={networkHashrate:c.hashrate,networkRevenueEur:c.paid_to_miners_usd_day*fx,observed:new Date(stamp*1000).toISOString(),source:'CoinSpectrum (CC BY 4.0)',maxAgeSeconds:28800};
    }
   }
  }
 }
 for(const id of Object.keys(coins))if(!coins[id])errors[id]='Нет свежего подтверждённого курса и данных сети';
 return res.json({observed:new Date().toISOString(),coins,errors});
}