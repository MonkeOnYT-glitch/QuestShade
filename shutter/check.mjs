// Shutter's own checks, no AI needed: node check.mjs .
import {pathToFileURL} from 'url';import {resolve} from 'path';const d=resolve(process.argv[2]||'.');const B=await import(pathToFileURL(d+'/src/brain.js'));const F=await import(pathToFileURL(d+'/src/facts.js'));
let bad=0;const ok=(w,c,x)=>{if(!c)bad++;console.log(c?'PASS':'FAIL',w,c?'':x??'')};
for(const p of ['QuestShade > Camera > Zoom (field of view)','BoneMenu > QuestShade > Your view (headset) > Field of view (100 = normal).','QuestShade > Shadows > Shadows, then turn it off','QS Extras > Blood > Custom blood','BoneMenu > QS Extras > Slow-mo > Slow-mo effects (all)','QuestShade > Download QS Extras, then restart the game','QuestShade > Shadows > Shadow quality to Low','QuestShade > Camera > Where the camera sits > First person','QuestShade > DLSS 5 (new) > turn on Use DLSS 5','QuestShade > Presets (the look) > Edit preset > Colour: saturation, warmth','QuestShade > More > More camera settings > Third person: height','**QuestShade → Performance → Max FPS**.','QuestShade > Camera > Camera settings > Video fps and set it to 30','QuestShade > Presets > ReShade imports > Reload','QuestShade > DLSS 5 (new) > More DLSS 5 settings > Passes','QuestShade > Presets (the look) > Built-in presets > Vivid'])ok('real: '+p,!B.badPaths(p).length,B.badPaths(p));
for(const p of ['QuestShade > Camera > Depth of field','QuestShade > Camera > FOV slider','QuestShade > Shadows > Field of view','QuestShade > World > Blood','QuestShade > More > Slow-mo','QuestShade > QS Extras > Blood','QS Extras > Overlay','QuestShade > Settings > Shadows','QuestShade > DLSS 5 (new) > Upscaling'])ok('invented: '+p,B.badPaths(p).length===1);
for(const l of F.FACTS.split('\n'))for(const p of B.badPaths(l))ok('facts line: '+l.slice(0,100),false,p);
const K=F.MENU+F.FACTS+'\nNewest normal version: v2.0.40';const c=(o)=>B.check({action:'reply',quote:'',...o},K,'');
ok('invented quote',/quote/.test(c({text:'Yes it does.',quote:'QuestShade can stream to Instagram and Facebook with one click'})));
ok('denial without a line',/possible/.test(c({text:"You can't change FOV for videos.",quote:'Field of view = the FOV you see in the headset, 100 = normal'})));
ok('denial with a line',!c({text:"You can't, there is no setting for 1080p.",quote:'Videos are 720p on every headset, on purpose: 1080p made the game lag too much. There is no setting for 1080p.'}));
ok('unknown version',/version/.test(c({text:'Fixed in 2.1.7',quote:'x'})));ok('unknown setting',/setting/.test(c({text:'Set DofAmount = 2'})));
ok('small talk',!c({text:"You're welcome!"}));ok('good answer',!c({text:'QuestShade > Camera > Zoom (field of view), higher is wider.',quote:"For photos, videos and clips it's QuestShade > Camera > Zoom (field of view)."}));
ok('path without a quote',/without/.test(c({text:'QuestShade > Shadows > Shadows'})));
ok('empty mention',/>>> sam \[replying to bob: "how do i zoom"\]: \(only mentions you\)/.test(B.conversation([{who:'x',text:'hi'},{who:'sam',text:'',mark:true,to:{who:'bob',text:'how do i zoom'}}])));
const L=v=>B.logFacts(`[1] QuestShade v${v}\n`,'2.0.40');ok('log newest',/IS the newest/.test(L('2.0.40')));ok('log old',/updating is the first/.test(L('2.0.31')));ok('log beta',/a beta/.test(L('2.0.41')));
console.log(bad?bad+' FAILED':'ALL PASS');
console.log('chars',F.MENU.length+F.FACTS.length);
