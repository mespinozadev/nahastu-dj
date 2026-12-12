const { chromium } = require('playwright'); const fs=require('fs');
(async()=>{ const b=await chromium.launch(); const p=await b.newPage();
 const jobs=[['nahastu-small.svg',[16,20,24,32]],['nahastu.svg',[40,48,64,96,128,256,512]]];
 for (const [f,sizes] of jobs){ const svg=fs.readFileSync(f,'utf8');
  for(const s of sizes){ await p.setViewportSize({width:s,height:s});
   await p.setContent(`<html><body style="margin:0;background:transparent">${svg.replace('width="256" height="256"',`width="${s}" height="${s}"`)}</body></html>`);
   await p.locator('svg').screenshot({path:`png_${s}.png`,omitBackground:true}); } }
 await b.close();})();
