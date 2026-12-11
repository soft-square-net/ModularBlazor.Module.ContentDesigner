import {admin} from './api.mjs';
const id=process.argv[2]||1;
const d=await admin.api.get(`/api/contentdesigner/posts/${id}/design`);
const o={version:d.version};
for(const v of ['mobile','tablet','desktop','amp']){const x=d.draft[v];o[v]={mode:x.mode,base:x.base,bv:x.baseVersion,pl:x.placements?.map(p=>p.part.replace('prop:','')+(p.hidden?'(hidden)':'')+(p.span?`[${p.span}]`:'')).join(',')};}
console.log(JSON.stringify(o,null,1));
