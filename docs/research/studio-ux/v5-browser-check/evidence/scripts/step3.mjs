import {admin} from './api.mjs';
const id=1; const step=process.argv[2];
const get=()=>admin.api.get(`/api/contentdesigner/posts/${id}/design`);
const put=async(view,fn)=>{const d=await get();const v=structuredClone(d.draft[view]);fn(v);return admin.api.put(`/api/contentdesigner/posts/${id}/design/views/${view}`,{version:d.version,design:v});};
const pub=async()=>{const d=await get();const r=await admin.api.send('POST',`/api/contentdesigner/posts/${id}/design/publish`,{version:d.version},{allow:[409]});console.log('publish',r.status,JSON.stringify(r.json??r.text).slice(0,900));};
if(step==='a'){ await put('mobile',v=>v.placements.forEach(p=>{if(p.part==='prop:description'||p.part==='prop:author')p.hidden=false;})); await pub(); }
if(step==='b'){ await put('desktop',v=>{v.placements.forEach(p=>{if(p.part==='prop:author')p.hidden=false; if(p.part==='prop:datePublished'){p.regionId='aside';}}); v.regions.push({id:'aside',kind:'Section',parentId:'main',order:1,hidden:false,span:null,tokens:{layout:'standard'}});}); await pub(); }
