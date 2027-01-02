import { computed, reactive } from 'vue';
import defaults from '../defaults/settings.default.json' with { type: 'json' };

export const EDITOR_FONT_SIZES_PT = [8, 9, 10, 10.5, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72];
export const PREVIEW_ZOOM_LEVELS_PERCENT = [50, 67, 75, 80, 90, 100, 110, 125, 150, 175, 200, 250, 300];

export const defaultZoom = {
    editorFontSizePt: defaults.extras.editorFontSizePt,
    previewZoomPercent: defaults.extras.previewZoomPercent,
};

export const zoom = reactive({ ...defaultZoom });
export const editorFontSizePx = computed(() => zoom.editorFontSizePt * 96 / 72);
