import { game, registerMod, metadata } from "./game/api.ts";
import { installShapes } from "./game/shapes.ts";
import { installSignals } from "./game/signals.ts";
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
import { installWireTunnels } from "./game/wire-tunnels.ts";
import { installDiagnostics } from "./game/diagnostics.ts";
import { installLab } from "./game/lab.ts";
import { installLabHUD } from "./game/lab-hud.ts";
import { installMcpAdapter } from "./game/mcp-adapter.ts";

class Twelvefold extends game.Mod {
    init(): void {
        installDiagnostics(this);
        installMcpAdapter();
        installShapes(this);
        installSignals(this);
        installMachineSystem(this);
        installMachines(this);
        installLogistics(this);
        installWorld(this);
        installItemTransfer(this);
        installCircuits(this);
        installSmartTunnel(this);
        installWireTunnels(this);
        installTheme(this);
        installIntegration(this);

        installToolbar(this);
        installPlacement(this);
        installViewer(this);
        installInspector(this);
        installTranslations(this);
        installTutorials(this);
        installPersistence(this);
        installLab(this);
        installLabHUD(this);
    }
}
registerMod(Twelvefold, metadata);
