import { game, patch, type Engine } from "./api.ts";
import { text } from "../i18n/index.ts";

export type ToolbarMode = "categorized" | "classic";
export const TOOLBAR_SETTING = "twelvefoldToolbarMode";
/** 使用原版设置外观及选项对话框；值仍归模组设置，不混入原版设置存档。 */
export function installSettings(mod: Engine): void {
    if (!mod.settings || Array.isArray(mod.settings) || typeof mod.settings !== "object") mod.settings = {};
    if (!["categorized", "classic"].includes(mod.settings.toolbarMode)) mod.settings.toolbarMode = "categorized";
    class ToolbarSetting extends game.EnumSetting {
        private saving = false;
        constructor() {
            super(TOOLBAR_SETTING, {
                options: ["categorized", "classic"], category: game.enumCategories.userInterface, restartRequired: false,
                valueGetter: (mode: ToolbarMode) => mode,
                textGetter: (mode: ToolbarMode) => text({ app: mod.app }, `toolbar.mode.${mode}`),
                descGetter: (mode: ToolbarMode) => text({ app: mod.app }, `toolbar.location.${mode}`),
            });
        }
        syncValueToElement(): void { this.element.textContent = text({ app: this.app }, `toolbar.mode.${mod.settings.toolbarMode}`) }
        modify(): void {
            if (this.saving) return;
            const root = { app: this.app };
            this.dialogs.showOptionChooser(text(root, "toolbar.settings"), {
                active: mod.settings.toolbarMode,
                options: this.options.map((mode: ToolbarMode) => ({ value: mode, text: this.textGetter(mode), desc: this.descGetter(mode) })),
            }).optionSelected.add(async (mode: ToolbarMode) => {
                if (this.saving || !this.validate(mode) || mode === mod.settings.toolbarMode) return;
                this.saving = true;
                const previous = mod.settings.toolbarMode;
                mod.settings.toolbarMode = mode; this.syncValueToElement();
                try { await mod.saveSettings() }
                catch (error) {
                    mod.settings.toolbarMode = previous; this.syncValueToElement();
                    console.error("Twelvefold: failed to save toolbar mode", error);
                    this.dialogs.showWarning(text(root, "toolbar.settings"), text(root, "toolbar.saveFailed"));
                } finally { this.saving = false }
            });
        }
    }
    patch(mod, game.SettingsState, "onEnter", function (original, args) {
        const result = original(...args), setting = new ToolbarSetting();
        const category = this.htmlElement.querySelector(`[data-category="${game.enumCategories.userInterface}"]`);
        const wrapper = document.createElement("div"); wrapper.innerHTML = setting.getHtml(this.app);
        const row = wrapper.firstElementChild!; category.appendChild(row);
        const value = row.querySelector(`[data-setting="${TOOLBAR_SETTING}"]`)!;
        setting.bind(this.app, value, this.dialogs); setting.syncValueToElement();
        this.trackClicks(value, () => setting.modify(), { preventDefault: false });
        return result;
    });
}
