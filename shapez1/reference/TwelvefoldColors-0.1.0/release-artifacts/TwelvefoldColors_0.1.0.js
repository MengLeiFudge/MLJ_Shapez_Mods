// Twelvefold Colors / 十二工坊·多颜色（超难） 0.1.0 | mlj-twelvefold-colors | shapez 1
// Generated from TypeScript. Source: TwelvefoldColors/src/main.ts
"use strict";
(() => {
  // <define:__MOD_METADATA__>
  var define_MOD_METADATA_default = { id: "mlj-twelvefold-colors", name: "Twelvefold Colors / 十二工坊·多颜色（超难）", version: "0.1.0", author: "MengLei", website: "https://github.com/MengLeiFudge", description: "Optional 13-color challenge for Twelvefold MAM 0.2.17 or later. Adds biased colors and repeated dyeing back to primary colors. Requires Twelvefold; restart after adding or removing this extension.", minimumGameVersion: ">=1.5.6", settings: [], doesNotAffectSavegame: false };

  // Twelvefold/src/game/api.ts
  var game = shapez;
  var registerMod = $shapez_registerMod;
  var metadata = define_MOD_METADATA_default;
  var direction = { top: game.enumDirection.top, right: game.enumDirection.right, bottom: game.enumDirection.bottom, left: game.enumDirection.left };

  // TwelvefoldColors/src/main.ts
  var TwelvefoldColors = class extends game.Mod {
    init() {
    }
  };
  registerMod(TwelvefoldColors, metadata);
})();
