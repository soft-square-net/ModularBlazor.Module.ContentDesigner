import {admin} from './api.mjs';
const d=await admin.api.get('/api/contentdesigner/posts/1/design');
const m=structuredClone(d.draft.mobile);
for(const p of m.placements){ if(p.part==='prop:description')p.hidden=true; if(p.part==='prop:datePublished')p.span='6'; }
const r=await admin.api.put('/api/contentdesigner/posts/1/design/views/mobile',{version:d.version,design:m});
console.log(r.version);
const c=await admin.api.get('/api/contentdesigner/posts/1/design/views/desktop/resync'); console.log(JSON.stringify(c,null,1));
