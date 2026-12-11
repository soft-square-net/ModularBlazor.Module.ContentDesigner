const E='file:///D:/ASP/Claude/ModularBlazor/_wt/v5ws/Samples/e2e/lib/';
const flow=await import(E+'newsroom.ts'); const {uploadLeadImage}=await import(E+'image.ts'); const env=await import(E+'env.ts');
import fs from 'node:fs';
const admin=await flow.admin();
const {writerId}=await flow.prepareTenant(admin.api);
await flow.ensurePostKind(admin.api);
const story=flow.newStory();
const image=await uploadLeadImage(admin.api,`harbor-${story.stamp}.png`);
const w=await flow.actAs(admin.api,admin.token,writerId,'v5 seed');
let id;
try{ id=await flow.writePost(w.api,story,image);}finally{await w.end();}
const {claims}=await import(E+'auth.ts');
const pub=await flow.reviewAndPublish(admin.api,String(claims(admin.token).sub),id);
const w2=await flow.actAs(admin.api,admin.token,writerId,'v5 seed design');
let d; try{ d=await flow.arrangeAndPublishDesign(w2.api,id);}finally{await w2.end();}
const out={id,publicId:pub.publicId,story,en:await flow.publicPath(admin.api,id,'en'),ar:await flow.publicPath(admin.api,id,'ar'),writerId};
fs.writeFileSync('seed1.json',JSON.stringify(out,null,1)); console.log(out);
const des=await admin.api.get(`/api/contentdesigner/posts/${id}/design`); fs.writeFileSync('design-before.json',JSON.stringify(des,null,1));
