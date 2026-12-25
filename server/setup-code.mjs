// Makes a one-time link for choosing a new password for the ban menu (Ctrl+F1 on the website). Needs the Cloudflare sign-in of this PC.
//   node setup-code.mjs [hours it works, 48]      prints the link. The server keeps only a scramble of the code.
import { execFileSync } from "node:child_process";
import { createHash, randomBytes } from "node:crypto";
const code = randomBytes(24).toString("hex"), kept = createHash("sha256").update("code|" + code).digest("hex"), until = Date.now() + (+process.argv[2] || 48) * 3600_000, where = process.argv[3] === "local" ? ["--local", "--persist-to", process.argv[4]] : ["--remote"];
execFileSync("npx", ["wrangler", "d1", "execute", "questshade-presets", ...where, "--command", `"INSERT INTO boss (k, v, until) VALUES ('code', '${kept}', ${until}) ON CONFLICT (k) DO UPDATE SET v = '${kept}', until = ${until}"`], { shell: true, stdio: ["ignore", "ignore", "inherit"], cwd: import.meta.dirname });
console.log("https://monkeonyt-glitch.github.io/QuestShade/#admin=" + code);
