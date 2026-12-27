import { build } from "esbuild";
import fs from "node:fs";
import path from "node:path";
const result = await build({
    entryPoints: ["worker.mjs"], outfile: "agent.mjs", format: "esm",
    bundle: true, platform: "node", target: "node26", metafile: true,
    banner: { js: 'import {createRequire as __req} from "node:module";const require=__req(import.meta.url);' }
});
const load = file => fs.readFileSync(file, "utf8");
const included = new Set(["node_modules/node-win-x64"]);
for (const name of Object.keys(result.metafile.inputs)) {
    if (!name.startsWith("node_modules/")) continue;
    let folder = path.dirname(name);
    while (folder !== "." && (!fs.existsSync(path.join(folder,"package.json")) ||
        !JSON.parse(load(path.join(folder,"package.json"))).version)) folder = path.dirname(folder);
    if (folder === ".") throw new Error("Missing package for " + name);
    included.add(folder);
}
const notices = ["AuraTools / Aura.TacticalAgent — Windows x64", load("NOTICE.txt")];
for (const folder of [...included].sort()) {
    const info = JSON.parse(load(path.join(folder,"package.json")));
    const title = info.name + " " + info.version + " (" + info.license + ")";
    notices.push(title);
    const files = fs.readdirSync(folder).filter(f => /^(licen[sc]e|copying|notice)(\..*)?$/i.test(f) && fs.statSync(path.join(folder,f)).isFile());
    if (info.name === "node-win-x64") notices.push(load("node-license.txt"));
    else if (info.name.startsWith("@earendil-works/")) notices.push(load("pi-license.txt"));
    else if (!files.length) throw new Error("Missing license for " + title);
    else for (const file of files) notices.push(load(path.join(folder,file)));
}
fs.mkdirSync("../win-x64",{recursive:true});
fs.writeFileSync("../win-x64/NOTICE.txt", notices.join("\n\n"));
fs.writeFileSync("sea.json", JSON.stringify({main:"agent.mjs", mainFormat:"module",
    disableExperimentalSEAWarning:true, output:"../win-x64/Aura.TacticalAgent.exe"}));
