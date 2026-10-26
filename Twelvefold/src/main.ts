import { game, registerMod, metadata } from "./game/api.ts";
import { installShapes } from "./game/shapes.ts";
import { installScalars } from "./game/signals.ts";
import { installMachineSystem } from "./game/machine-system.ts";
import { installMachines } from "./game/buildings.ts";
import { installLogistics } from "./game/logistics.ts";
import { installWorld } from "./game/world.ts";
import { installItemTransfer } from "./game/item-transfer.ts";
import { installCircuits } from "./game/circuits.ts";
import { installIntegration } from "./game/integration.ts";
import { installToolbar } from "./game/toolbar.ts";
import { installPlacement } from "./game/placement.ts";
import { installViewer } from "./game/viewer.ts";
import { installTheme } from "./game/theme.ts";
import { installInspector } from "./game/inspector.ts";
import { installTranslations } from "./i18n/index.ts";
import { installTutorials } from "./game/tutorials.ts";
import { installPersistence } from "./game/state.ts";
import { installSmartTunnel } from "./game/smart-tunnel.ts";
import { configureColors } from "./domain/shape.ts";
import { installSettings } from "./game/settings.ts";

class Twelvefold extends game.Mod {
    init(): void {
        // appBooted 在全部模组 init 完成后触发，扩展文件的加载先后不影响规则。
        this.signals.appBooted.add(() => configureColors(game.MODS.mods.some((mod: { metadata: { id: string } }) => mod.metadata.id === "colors") ? 13 : 7));
        installShapes(this);
        installScalars(this);
        installMachineSystem(this);
        installMachines(this);
        installLogistics(this);
        installWorld(this);
        installItemTransfer(this);
        installCircuits(this);
        installSmartTunnel(this);
        installTheme(this);
        installIntegration(this);
        installSettings(this);
        installToolbar(this);
        installPlacement(this);
        installViewer(this);
        installInspector(this);
        installTranslations(this);
        installTutorials(this);
        installPersistence(this);
    }
}
registerMod(Twelvefold, metadata);
