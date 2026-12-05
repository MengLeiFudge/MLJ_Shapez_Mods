import { strict as assert } from "node:assert";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { build } from "esbuild";

const directory = fileURLToPath(new URL("../", import.meta.url));
const metadata = JSON.parse(readFileSync(new URL("../mod.json", import.meta.url), "utf8"));
const { outputFiles } = await build({
    stdin: {
        contents: `export { installMcpAdapter } from "./src/game/mcp-adapter.ts";
            export { progress } from "./src/game/state.ts";`,
        resolveDir: directory,
    },
    bundle: true, platform: "node", format: "cjs", write: false,
    loader: { ".png": "dataurl" }, define: { __MOD_METADATA__: JSON.stringify(metadata) },
});
const module = { exports: {} }, registry = {};
const game = { Component: class {}, enumDirection: { top: "top", right: "right", bottom: "bottom", left: "left" } };
new Function("module", "shapez", "$shapez_registerMod", "globalThis", outputFiles[0].text)(
    module, game, () => {}, { __SHAPEZ_MCP_ADAPTERS__: registry },
);
module.exports.installMcpAdapter();
const adapter = registry.twelvefold;
const root = { map: { seed: 7 }, gameMode: { isBuildingExcluded: () => false } };
const state = module.exports.progress(root);

const shape = key => Object.freeze({ kind: "shape", key });
const color = key => Object.freeze({ kind: "color", key });
const makeMachine = (kind, inputs = 1) => Object.freeze({ components: Object.freeze({
    TwelvefoldMachine: Object.freeze({ kind, inputs: Object.freeze(Array(inputs).fill(null)), outputs: Object.freeze([null]), progress: .75 }),
}) });

test("用运行中的目录和真实 operate 预估切缝、旋转、渗染，过程中只读", () => {
    assert.strictEqual(adapter, registry[metadata.id]);
    const cut = makeMachine("seamCut"), rotate = makeMachine("rotate4"), paint = makeMachine("seepPaint", 2);
    const initial = "eu".repeat(12);
    const before = JSON.stringify(state.serialize());
    const cutSpec = adapter.describeMachine(root, cut);
    const rotateSpec = adapter.describeMachine(root, rotate);
    const paintSpec = adapter.describeMachine(root, paint);
    assert.equal(cutSpec.batchesPerSecond, state.speed);
    assert.equal(paintSpec.batchesPerSecond, state.speed / 6);
    assert.deepEqual(paintSpec.inputs, [{ role: "shape", count: 1, slot: 0 }, { role: "color", count: 1, slot: 1 }]);
    const cutResult = adapter.evaluate(cutSpec, Object.freeze([shape(initial)]));
    assert.equal(cutResult.outputs[0].key, "Eu" + "eu".repeat(11));
    const rotated = adapter.evaluate(rotateSpec, [shape(cutResult.outputs[0].key)]).outputs[0].key;
    assert.equal(rotated, "eu".repeat(4) + "Eu" + "eu".repeat(7));
    const painted = adapter.evaluate(paintSpec, [shape(rotated), color("red")]);
    assert.equal(painted.outputs[0].key, "eu".repeat(3) + "erEr" + "eu".repeat(7));
    assert.equal(adapter.evaluate(paintSpec, [shape(rotated)]).error.code, "missing_input");
    assert.equal(adapter.evaluate(paintSpec, [shape(rotated), color("white")]).error.code, "invalid_color");
    assert.equal(JSON.stringify(state.serialize()), before);
    assert.equal(paint.components.TwelvefoldMachine.progress, .75);
});

test("电路模板机按声明的固定模板求值", () => {
    const spec = adapter.describeMachine(root, makeMachine("templateCut"));
    assert.deepEqual(spec.signalSlots, [{ slot: 0, role: "template" }]);
    const input = shape("eu".repeat(12));
    assert.equal(adapter.evaluate(spec, [input]).error.code, "missing_template");
    assert.equal(adapter.evaluate(spec, [input], { template: "Eu" + "eu".repeat(11) }).outputs[0].slot, 0);
});

test("无 root 的配方描述按目录返回槽位角色与模板标记", () => {
    assert.deepEqual(adapter.describeRecipeMachine("seamCut"), { inputs: [{ slot: 0, role: "shape" }] });
    assert.deepEqual(adapter.describeRecipeMachine("seamCut", "default"), { inputs: [{ slot: 0, role: "shape" }] });
    assert.deepEqual(adapter.describeRecipeMachine("tf_machine_seepPaint", "default"), { inputs: [{ slot: 0, role: "shape" }, { slot: 1, role: "color" }] });
    assert.deepEqual(adapter.describeRecipeMachine("templateCut"), { inputs: [{ slot: 0, role: "shape" }], template: true });
    assert.equal(adapter.describeRecipeMachine("seamCut", "mirrored"), null);
    assert.equal(adapter.describeRecipeMachine("tf_machine_nope"), null);
    assert.equal(adapter.describeRecipeMachine("belt"), null);
});

test("配方描述可直接拼出 evaluate 入参，变体严格匹配", () => {
    const paint = adapter.describeRecipeMachine("seepPaint", "default");
    const paintSpec = adapter.describeMachine(root, makeMachine("seepPaint", 2));
    assert.equal(paintSpec.variant, "default");
    const inputs = [shape("eu".repeat(12)), color("red")];
    const painted = adapter.evaluate({ buildingId: paintSpec.buildingId, variant: paintSpec.variant }, inputs);
    assert.deepEqual(painted, adapter.evaluate({ buildingId: "seepPaint" }, inputs));
    assert.equal(painted.error, undefined);
    assert.deepEqual(paint.inputs.map(({ role }) => role), ["shape", "color"]);
    assert.equal(adapter.evaluate({ buildingId: "seepPaint", variant: "mirrored" }, [shape("eu".repeat(12)), color("red")]).error.code, "spec_mismatch");
    assert.equal(adapter.evaluate({ buildingId: "seepPaint", variant: "default" }, [shape("eu".repeat(12)), color("white")]).error.code, "invalid_color");
    const cut = adapter.evaluate({ buildingId: "seamCut", variant: "default" }, [shape("eu".repeat(12))]);
    assert.equal(cut.outputs[0].key, "Eu" + "eu".repeat(11));
    assert.equal(adapter.evaluate({ buildingId: "tf_machine_unknown" }, [shape("eu".repeat(12))]).error.code, "unknown_machine");
});
