// 离线审阅工具。只把已核对的参考图放进本机 build 目录下的图册。
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const root = path.resolve(__dirname, '../..');
const master = path.join(root, 'src/resource/Terrias/GUI/Masters/EndlessAbyss');
const target = path.join(root, 'build/gui/EndlessAbyss');
const read = file => fs.readFileSync(file, 'utf8');
const sheet = JSON.parse(read(path.join(master, 'ArtSheet.json')));
const stage = path.join(root, '开发参考资料/资源解包', sheet.hostBuild,
    '导出/ExportedProject/Assets/Resources/icon/map/新素材');
const hash = data => crypto.createHash('sha256').update(data).digest('hex');
const embedded = new Map();
function image(file, expected) {
    if (!embedded.has(file)) {
        const data = fs.readFileSync(file);
        if (expected && hash(data) !== expected.sha256)
            throw Error('原稿与清单不一致，请核对来源 ' + expected.id);
        embedded.set(file, 'data:image/png;base64,' + data.toString('base64'));
    }
    return embedded.get(file);
}
function scene(page) {
    return read(path.join(master, page.path)).replace(/xlink:href="([^"#]*?\.png)"/g, (_, source) => {
        const part = sheet.originals.images.find(i => i.path === source);
        const file = path.resolve(master, source);
        if (!part && !['ButtonFace.png', 'ButtonRim.png'].some(name =>
            file === path.join(root, 'src/resource/Core/GUI/Sources/Common/Buttons', name)))
            throw Error('未登记的图案 ' + source);
        return 'xlink:href="' + image(file, part) + '"';
    });
}

if (process.argv.length !== 3)
    throw Error('请运行 node tools/Build/EndlessAbyssReview.cjs "本轮地图实机图.png"');
const inputs = new Map();
inputs.set('MapRef', image(path.resolve(process.argv[2]), sheet.localOnly.screen));
for (const layer of sheet.localOnly.stage)
    inputs.set(layer.id, image(path.join(stage, layer.file), layer));
for (const page of sheet.masters) inputs.set(page.id, scene(page));
const html = read(path.join(__dirname, 'EndlessAbyssReview.html')).replace(/\{\{(\w+)\}\}/g, (_, name) => {
    if (!inputs.has(name)) throw Error('缺少审阅素材 ' + name);
    return inputs.get(name);
});
fs.mkdirSync(target, { recursive:true });
// 浏览器以独立 SVG 打开时也能显示插图。原稿仍保留相对链接，便于编辑器换图。
for (const page of sheet.masters)
    fs.writeFileSync(path.join(target, page.path), inputs.get(page.id), 'utf8');
const output = path.join(target, 'Gallery.html');
fs.writeFileSync(output, html, 'utf8');
console.log(output);
