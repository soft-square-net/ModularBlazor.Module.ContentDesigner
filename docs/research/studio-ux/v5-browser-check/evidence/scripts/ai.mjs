import {admin} from './api.mjs';
for(const id of [1,2]){
 const v=await admin.api.send('GET',`/api/ai/compose/values?postId=${id}&part=prop:description`,undefined,{allow:[400,403,404,409,500,503]});
 console.log('post',id,'values',v.status,JSON.stringify(v.json??v.text).slice(0,300));
 const s=await admin.api.send('POST','/api/ai/compose',{postId:id,part:'prop:description',mode:'compose',culture:'en'},{allow:[400,403,404,409,500,503]});
 console.log('post',id,'start',s.status,JSON.stringify(s.json??s.text).slice(0,300));
 const jid=s.json?.jobId; if(jid){ for(let i=0;i<30;i++){ await new Promise(r=>setTimeout(r,2000)); const j=await admin.api.send('GET',`/api/ai/jobs/${jid}`,undefined,{allow:[404]}); if(j.json?.state&&!['Queued','Running','queued','running'].includes(j.json.state)){console.log(' job',JSON.stringify(j.json).slice(0,300)); const r=await admin.api.send('GET',`/api/ai/jobs/${jid}/result`,undefined,{allow:[404,409]}); console.log(' result',r.status,JSON.stringify(r.json??r.text).slice(0,400)); break;} } }
}
