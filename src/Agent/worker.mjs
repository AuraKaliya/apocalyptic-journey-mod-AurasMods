import { createInterface } from "node:readline";
import { Agent } from "@earendil-works/pi-agent-core";
import { streamSimple } from "@earendil-works/pi-ai/api/openai-completions";
import { int, obj, str } from "@earendil-works/pi-schema";
import { countTokens } from "gpt-tokenizer/encoding/o200k_base";

// One pipe per local conversation. Pi owns model turns, tool dispatch, cancellation and the transcript.
const pipe = createInterface({ input: process.stdin, crlfDelay: Infinity });
let retained, active;
function send(job, data) {
    if (active === job) process.stdout.write(JSON.stringify({ Request: job.id, ...data }) + "\n");
}
function abort(job) {
    job.cancelled = true;
    job.pending?.reject(new Error("cancelled"));
    job.agent?.abort();
}
function investigationTools(job, advice) {
    let serial = 0;
    function tool(name, description, parameters) {
        return { name, label: name, description, parameters,
            async execute(_, args) {
                const call = ++serial;
                if (job.cancelled || job.pending) throw new Error();
                if (job.finalOnly) return {content:[{type:"text",text:"调查已停止，请只依据已有资料回答。"}],details:{}};
                job.calls++;
                const text = await new Promise((resolve, reject) => {
                    job.pending = { call, resolve, reject };
                    send(job, { Ask: name, Call: call, Args: args });
                });
                return { content: [{ type: "text", text }], details: {} };
            }
        };
    }
    return [
        tool("read_rule", "按本次规则索引读取可见对象的当前规则，编号从 0 开始。", obj({index:int()})),
        tool("read_trial", "按编号查看已有试算、估算或随机假设，编号从 0 开始。", obj({index:int()})),
        tool("list_knowledge", "浏览获准的库。传空 ref 看目录，传库号看章节，传 库号:章节号 看条目。page 从 0 开始。", obj({ref:str(),page:int()})),
        tool("search_knowledge", "按原话、对象名、别名或关键词搜已选来源，优先当前对象。可改写或翻页。", obj({query:str(),page:int()})),
        tool("read_knowledge", "读取库条目，ref 取自目录或搜索结果。page 从 0 开始。", obj({ref:str(),page:int()})),
        tool("related_knowledge", "展开该条目所关联的规则、状态、攻略和经验。", obj({ref:str(),page:int()})),
        tool("observe_battle", "只读当前快照。section 选 board、actions、history、adventure 或 objects，page 从 0 开始。",obj({section:str(),page:int()})),
        tool("simulate_battle", "按候选编号或 H1@U2,H3 这种起手实牌和目标试算，逗号分隔至多六步，| 对比三条路线，原始编号末尾 ? 展开随机结果。", obj({route:str()})),
        ...(advice ? [
            tool("battle_read", "查本人本场的 player、deck、hand、draw、discard、piles、relics、units、statuses、intents、history、effects、statistics、changes、plan、risk。page 从 0 开始。", obj({section:str(),page:int()})),
            tool("battle_candidates", "推演 prefix 后再列合法行动和收益依据，如 H2,H1@U3。空串为当前。page 从 0 开始。", obj({prefix:str(),page:int()})),
            tool("battle_card_history", "按起手实牌 H1 或牌名查本场历史。", obj({card:str(),page:int()})),
            tool("recommend_plan", "提交本场方针和待核对的联动线索，不能改变生效计划。一般留空 route，若需比较，可用 H1@U2,H3 或 S1 或 END，最多六步。strategy 写简短本场策略。marks 可用 keep:H1,risk:U2,focus:S1,choose:H2。还可关注遗物 R1、状态 B1、draw、discard，先读对应页面获取标号。费用、目标、伤害与排序由本地核算，无标注时 marks 留空。", obj({route:str(),strategy:str(),marks:str()}))
        ] : [])
    ];
}
const number = (value, min, max) => {
    if (!Number.isSafeInteger(value) || value < min || value > max) throw new Error();
    return value;
};
function lookup(name, description, rows) {
    return {
        name, label: name, description, parameters: obj({ index: int() }),
        async execute(_, { index }) {
            const available = Number.isSafeInteger(index) && index >= 0 && index < rows.length;
            const text = available ? rows[index] : "本次可见范围内没有该条目。";
            return { content: [{ type: "text", text }], details: {} };
        }
    };
}


async function run(request, job) {
    let used = 0;
    const failure = Error => ({ Error, Text: "", Used: used });
    const p = request.Profile;
    const endpoint = new URL(p.Endpoint);
    const loopback = ["localhost", "127.0.0.1", "[::1]"].includes(endpoint.hostname);
    if (endpoint.username || endpoint.password || endpoint.search || endpoint.hash ||
        !(endpoint.protocol === "https:" || (loopback && endpoint.protocol === "http:")) ||
        typeof p.Model !== "string" || !p.Model.trim()) throw new Error();
    const name = p.KeyVariable || "";
    if (name && !/^[A-Za-z_][A-Za-z0-9_]{0,127}$/.test(name)) return failure("请填写环境变量名。");
    const key = name ? (name === process.env.AURA_MODEL_KEY_NAME ? process.env.AURA_MODEL_SECRET : undefined) : "local";
    if (!key?.trim()) return failure("本机未配置相应的模型凭据。");
    const probe = request.Session === "probe";
    const context = number(p.Context, 2048, 4194304);
    const input = number(p.InputTokens ?? context, 512, context);
    const advice = request.Session === "advice" || request.Session === "guidance";
    const quick = request.Speed === "quick";
    const output = probe ? 64 : Math.min(quick ? (request.Session === "guidance" ? 640 : 1536) : 1048576,
        number(p.Tokens, 64, Math.min(1048576, context - 512)));
    const turns = probe ? 0 : Math.min(request.Session === "guidance" ? 2 : 128, number(p.Tools, 0, 128));
    const timeout = number(p.Seconds, 1, 600) * 1000;
    const model = {
        id: p.Model, name: p.Model, provider: "aura", api: "openai-completions",
        baseUrl: endpoint.href.replace(/\/+$/, ""), reasoning: false, input: ["text"],
        contextWindow: context, maxTokens: output,
        cost: { input: 0, output: 0, cacheRead: 0, cacheWrite: 0 },
        compat: { supportsDeveloperRole: false, supportsStore: false, maxTokensField: endpoint.hostname === "api.openai.com" ? "max_completion_tokens" : "max_tokens" }
    };
    const tools = turns ? request.Investigate ? investigationTools(job, advice) : [
        lookup("read_rule", "按索引读取本次可见的机制或经验。", request.Knowledge),
        lookup("read_trial", "按索引读取整步试算、牌面估算或随机假设。估算与假设均不能视为已结算。", request.Forecasts)
    ] : [];
    const binding = JSON.stringify([p, request.Session]);
    const history = !request.Investigate && request.Keep && retained?.binding === binding ? retained.messages : [];
    retained = undefined;
    let rounds = 0, timedOut = false, exceeded = false, status = 0;
    const seen = new Set();
    const agent = job.agent = new Agent({
        initialState: { model, systemPrompt: probe ? "Reply briefly." : request.Instructions, tools, messages: history },
        toolExecution: "sequential",
        identity: { attribution: null, client: "AuraTools" },
        streamFn: (model, ctx, opts) => streamSimple(model, ctx, {
            ...opts, apiKey: key, maxTokens: output, maxRetries: 0,
            fetch: async (url, options) => {
                if (job.cancelled || options?.signal?.aborted) throw new Error();
                job.requests++;
                if (request.ObserveRequests) send(job, { Outgoing: job.requests });
                const response = await fetch(url, { ...options, redirect: "error" });
                status = response.status;
                return response;
            }
        }),
        onPayload(body) {
            // Each provider owns its wire format. Never send DeepSeek extensions to compatible gateways.
            if (endpoint.hostname === "api.deepseek.com" && (quick || probe || request.Speed === "deep")) {
                body.thinking = { type: request.Speed === "deep" ? "enabled" : "disabled" };
            }
            // Restrict the final turn to an answer. Check the actual provider payload, including tool schemas.
            if (job.finalOnly || rounds >= turns) { delete body.tools; delete body.tool_choice; }
            const prompt = countTokens(JSON.stringify(body)) + 32;
            if (prompt > input || prompt + output > context) { exceeded = true; throw new Error(); }
        },
        async beforeToolCall({ toolCall }) {
            const ref = JSON.stringify([toolCall.name, Object.entries(toolCall.arguments ?? {}).sort()]);
            if (ref.length > 2048) return { block: true, reason: "请缩短查询内容。" };
            if (job.finalOnly || rounds >= turns || seen.has(ref) || seen.size >= 128)
                return { block: true, reason: "请使用已查到的资料作答。", terminate: true };
            seen.add(ref);
        },
        finishTurn({ message, toolResults }) {
            const tokens = message.usage?.totalTokens || 0;
            used += tokens;
            if (request.ObserveRequests && job.requests && tokens > 0)
                send(job, { Receipt: job.requests, Tokens: tokens });
            if (toolResults.length && ++rounds > turns) return { action: "end" };
        }
    });
    if (job.id && advice) agent.subscribe(event => {
        if (job.cancelled || event.type !== "message_update") return;
        const chunk = event.assistantMessageEvent;
        if (chunk.type !== "text_delta" || !chunk.delta || job.emitted >= 17760) return;
        const part = chunk.delta.slice(0, 17760 - job.emitted);
        job.emitted += part.length;
        send(job, { Delta: part });
    });
    const clock = setTimeout(() => { timedOut = true; abort(job); }, timeout);
    try {
        await agent.prompt(probe ? "Reply OK." : request.Input);
    } catch {
        return failure("模型请求中断，请检查服务、参数与网络。");
    } finally {
        clearTimeout(clock);
    }
    if (timedOut) return failure("分析超时，请检查服务地址或超时设置。");
    if (exceeded) return failure("输入或上下文预算不足，请缩短问题或提高上限。");
    if (status === 401 || status === 403) return failure("服务拒绝访问，请检查密钥变量和模型权限。");
    if (status === 429) return failure("服务限流或额度不足，未重试。");
    const last = agent.state.messages.at(-1);
    if (probe && last?.role === "assistant" && last.stopReason === "length")
        return { Text: "连接成功，已达到测试长度上限。", Error: "", Used: used };
    if (last?.role !== "assistant" || last.stopReason !== "stop")
        return failure(last?.stopReason === "length" ? "回复达到长度上限，未采用不完整的结果。" :
            "模型未能完成请求，请检查服务地址、模型 ID、调用上限和工具支持。");
    const text = last.content.filter(c => c.type === "text").map(c => c.text).join("\n").trim();
    if (!text || text.length > 1048576) return failure("模型未返回有效内容。");
    if (!request.Investigate && request.Keep && !probe && !job.cancelled) {
        // Never reuse past tool results or their indices in another state.
        const pair = [agent.state.messages.findLast(m => m.role === "user"), last];
        const messages = [...history, ...pair].slice(-12);
        const room = Math.min(input, context - output) / 2;
        while (messages.length && countTokens(JSON.stringify(messages)) > room) messages.splice(0, 2);
        retained = { binding, messages };
    }
    return { Text: probe ? "连接成功" : text, Error: "", Used: used };
}

// The reader stays available while Pi is waiting for the network or a Core tool.
// Each private pipe owns one request at a time. Late frames cannot satisfy another call.
async function start(request, job) {
    let reply;
    try { reply = await run(request, job); }
    catch {
        retained = undefined;
        reply = { Text: "", Error: "模型请求失败，请检查服务、参数与网络。", Used: 0 };
    }
    if (job.cancelled) retained = undefined;
    send(job, { ...reply, Calls:job.calls, Requests:job.requests });
    active = undefined;
}
for await (const line of pipe) {
    try {
        if (line.length > 8388608) throw new Error();
        const message = JSON.parse(line);
        if (active) {
            if (!active.id || message.Request !== active.id) continue;
            if (message.Cancel || message.StateChanged) { abort(active); continue; }
            const wait = active.pending;
            if (!wait || message.Call !== wait.call || typeof message.Result !== "string" || message.Result.length > 65536) throw new Error();
            active.pending = undefined;
            if (message.FinalOnly === true) active.finalOnly = true;
            wait.resolve(message.Result);
        } else if (message.Profile) {
            active = { id:message.Request, calls:0, requests:0, emitted:0 };
            const job = active;
            const task = start(message, job);
            if (!job.id) await task;
        }
    } catch {
        if (active) abort(active);
        else process.stdout.write(JSON.stringify({ Text:"", Error:"顾问请求格式无效。", Used:0 })+"\n");
    }
}
if (active?.id) abort(active);
