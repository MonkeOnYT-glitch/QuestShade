import { parse, clean, looksLikeQuestion, aboutUs, logFacts } from "./src/brain.js"; import fs from "fs";
let bad=0;const is=(n,a,b)=>{if(JSON.stringify(a)!==JSON.stringify(b)){bad++;console.log("FAIL",n,a)}};
is("broken json",parse("hello").action,"skip");is("odd action",parse('{"action":"ban","text":"x"}').action,"skip");is("empty",parse('{"action":"reply","text":" "}').action,"skip");
is("fenced",parse('```json\n{"action":"reply","text":"ok"}\n```'),{action:"reply",text:"ok"});
is("pings",clean("hi @everyone <@123> <@&9>"),"hi everyone");is("channels stay",clean("<#123>"),"<#123>");
is("bad links",clean("a https://evil.com/x discord.gg/abc"),"a (link removed) (link removed)");is("our link",clean("https://github.com/MonkeOnYT-glitch/QuestShade/releases"),"https://github.com/MonkeOnYT-glitch/QuestShade/releases");
is("lookalike",clean("https://github.com/MonkeOnYT-glitch/QuestShadeFake"),"(link removed)");
is("q",looksLikeQuestion("how do i record")&&aboutUs("how do i record"),true);is("no q",looksLikeQuestion("nice clip"),false);
const l=logFacts(fs.readFileSync(process.argv[2],"utf8"));console.log(l.slice(0,900));is("log size",l.length>100&&l.length<=5000,true);console.log(bad?bad+" FAILED":"ALL PASS");
