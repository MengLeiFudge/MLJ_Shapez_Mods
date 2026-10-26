import { game, registerMod, metadata } from "../../Twelvefold/src/game/api.ts";

/** 独立扩展标识；Twelvefold 在全部模组加载后启用共用的十三色加工规则。 */
class TwelvefoldColors extends game.Mod {
    init(): void {}
}
registerMod(TwelvefoldColors, metadata);
