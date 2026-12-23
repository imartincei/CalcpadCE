// A leaf module, so the comment reader can share these key lists without an import cycle.
import type { MetadataSettingKey } from './catalog';

/**
 * A CSS length as the headless browser accepts it for a page margin: a number
 * with a unit, e.g. `2cm`, `0.5in`, `12mm`, `36pt`, `96px`. A bare number is
 * rejected because Puppeteer treats it as pixels, which is never what someone
 * setting a print margin means.
 */
export const CSS_LENGTH = /^\d*\.?\d+(cm|mm|in|pt|pc|px)$/i;
export const CSS_LENGTH_HINT = 'a length with a unit, e.g. 2cm, 0.5in, or 12mm';

const LENGTH_OR_PERCENT = /^\d*\.?\d+(cm|mm|in|pt|pc|px|%)$/i;
const LENGTH_OR_PERCENT_HINT = 'a length with a unit or a percentage, e.g. 2cm or 50%';
const CLASS_NAMES = /^\s*(-?[A-Za-z_][A-Za-z0-9_-]*(\s+|$))*$/;
const CLASS_NAMES_HINT = 'CSS class names separated by spaces';

function lengthKey(key: string, label: string): MetadataSettingKey {
  return { key, label, detail: `${label} — ${CSS_LENGTH_HINT}`, type: 'string', def: '', pattern: CSS_LENGTH, patternHint: CSS_LENGTH_HINT };
}

function offsetKey(key: string, label: string, detail: string): MetadataSettingKey {
  return { key, label, detail, type: 'string', def: '', pattern: LENGTH_OR_PERCENT, patternHint: LENGTH_OR_PERCENT_HINT };
}

const STYLE_KEY: MetadataSettingKey = {
  key: 'style', label: 'Style class', detail: "Class names from the document's <style> elements",
  type: 'string', def: '', pattern: CLASS_NAMES, patternHint: CLASS_NAMES_HINT,
};

/** Keys of `header` and `footer`, except `items`. Defaults are in `PDF_BAND_DEFAULTS`. */
export const PDF_BAND_KEYS: MetadataSettingKey[] = [
  STYLE_KEY,
  lengthKey('paddingTop', 'Top padding'),
  lengthKey('paddingRight', 'Right padding'),
  lengthKey('paddingBottom', 'Bottom padding'),
  lengthKey('paddingLeft', 'Left padding'),
];

/** Keys of one band item. An empty `align` follows the position. */
export const PDF_ITEM_KEYS: MetadataSettingKey[] = [
  { key: 'text', label: 'Text', detail: 'Text with {{fields}}', type: 'string', def: '' },
  {
    key: 'position', label: 'Position', detail: 'Where the item sits in the band', type: 'enum', def: 'left',
    options: [
      { value: 'left', label: 'Left' }, { value: 'middle', label: 'Middle' },
      { value: 'right', label: 'Right' }, { value: 'absolute', label: 'Absolute' },
    ],
  },
  offsetKey('x', 'X', "Distance from the page's left edge"),
  offsetKey('y', 'Y', "Distance from the page's top edge"),
  {
    key: 'align', label: 'Alignment', detail: 'Text alignment', type: 'enum', def: '',
    options: [{ value: 'left', label: 'Left' }, { value: 'center', label: 'Center' }, { value: 'right', label: 'Right' }],
  },
  { key: 'wrap', label: 'Wrap', detail: 'Wrap long text', type: 'boolean', def: true },
  offsetKey('maxWidth', 'Max width', 'Widest the text may be before wrapping'),
  STYLE_KEY,
];
