import { isPlainObject, specForKey, validateCatalogValue } from './catalog';
import { CSS_LENGTH, CSS_LENGTH_HINT, PDF_BAND_KEYS, PDF_ITEM_KEYS } from './pdf-band';

export { PDF_BAND_KEYS, PDF_ITEM_KEYS };
import type { MetadataSettingKey, SettingOption } from './catalog';
import { FILE_INFO_FIELDS, type FileInfo } from '../services/file-info';

export interface PdfSettings {
  format: string;
  orientation: string;
  marginTop: string;
  marginBottom: string;
  marginLeft: string;
  marginRight: string;
  /** Header title, from the file info's title rather than a setting; see {@link resolveEffectivePdfSettings}. */
  documentTitle?: string;
  showPageNumbers: boolean;
  showDate: boolean;
  showTitle: boolean;
  dateTimeFormat: string;
  headerFooterLines: string;
  lineColor: string;
}

export type PdfBandName = 'header' | 'footer';
export type PdfItemPosition = 'left' | 'middle' | 'right' | 'absolute';
export type PdfItemAlign = 'left' | 'center' | 'right';

export interface PdfBandItem {
  text?: string;
  position?: PdfItemPosition;
  x?: string;
  y?: string;
  align?: PdfItemAlign;
  wrap?: boolean;
  maxWidth?: string;
  style?: string;
  [key: string]: unknown;
}

export interface PdfBand {
  style?: string;
  paddingTop?: string;
  paddingRight?: string;
  paddingBottom?: string;
  paddingLeft?: string;
  /** A band is custom only when this is present; empty means blank. */
  items?: PdfBandItem[];
  [key: string]: unknown;
}

/** What a document's `pdf` comments can set, beyond the stored settings. */
export interface DocumentPdfSettings extends PdfSettings {
  header?: PdfBand;
  footer?: PdfBand;
  properties?: Record<string, string>;
}

const PAPER_FORMAT_OPTIONS: SettingOption[] = [
  { value: 'Letter', label: 'Letter (8.5 × 11 in)' },
  { value: 'Legal', label: 'Legal (8.5 × 14 in)' },
  { value: 'Tabloid', label: 'Tabloid (11 × 17 in)' },
  { value: 'Ledger', label: 'Ledger (17 × 11 in)' },
  { value: 'A0', label: 'A0' },
  { value: 'A1', label: 'A1' },
  { value: 'A2', label: 'A2' },
  { value: 'A3', label: 'A3' },
  { value: 'A4', label: 'A4' },
  { value: 'A5', label: 'A5' },
  { value: 'A6', label: 'A6' },
];

const HEX_COLOR = /^#[0-9a-f]{6}$/i;

/**
 * Recognized keys for the `pdf` object of a metadata comment — the PDF export settings a
 * document can pin for itself, curated rather than exhaustive. Keep in sync with
 * `Calcpad.Highlighter`'s `PdfSettingsDto` and the backend's
 * `PdfSettingsDto`/`PdfSettingsDefaults`.
 */
export const PDF_SETTING_KEYS: MetadataSettingKey[] = [
  { key: 'format', label: 'Paper size', detail: 'Page size', type: 'enum', def: 'Letter', options: PAPER_FORMAT_OPTIONS },
  {
    key: 'orientation', label: 'Orientation', detail: 'Page orientation', type: 'enum', def: 'portrait',
    options: [{ value: 'portrait', label: 'Portrait' }, { value: 'landscape', label: 'Landscape' }],
  },
  { key: 'marginTop', label: 'Top margin', detail: `Top page margin — ${CSS_LENGTH_HINT}`, type: 'string', def: '0.75in', pattern: CSS_LENGTH, patternHint: CSS_LENGTH_HINT },
  { key: 'marginBottom', label: 'Bottom margin', detail: `Bottom page margin — ${CSS_LENGTH_HINT}`, type: 'string', def: '0.75in', pattern: CSS_LENGTH, patternHint: CSS_LENGTH_HINT },
  { key: 'marginLeft', label: 'Left margin', detail: `Left page margin — ${CSS_LENGTH_HINT}`, type: 'string', def: '0.5in', pattern: CSS_LENGTH, patternHint: CSS_LENGTH_HINT },
  { key: 'marginRight', label: 'Right margin', detail: `Right page margin — ${CSS_LENGTH_HINT}`, type: 'string', def: '0.5in', pattern: CSS_LENGTH, patternHint: CSS_LENGTH_HINT },
  { key: 'showPageNumbers', label: 'Page numbers', detail: 'Show "Page n of m" in the footer', type: 'boolean', def: true },
  { key: 'showDate', label: 'Date', detail: 'Show the timestamp in the header', type: 'boolean', def: true },
  { key: 'showTitle', label: 'Title', detail: "Show the file's Info title (or the file name) in the header", type: 'boolean', def: true },
  { key: 'dateTimeFormat', label: 'Timestamp format', detail: '.NET date/time format string, e.g. M/d/yyyy h:mm tt', type: 'string', def: 'M/d/yyyy h:mm tt' },
  {
    key: 'headerFooterLines', label: 'Show header/footer lines', detail: 'Which separator line(s) to draw', type: 'enum', def: 'both',
    options: [
      { value: 'both', label: 'Both' }, { value: 'header', label: 'Header only' },
      { value: 'footer', label: 'Footer only' }, { value: 'none', label: 'None' },
    ],
  },
  { key: 'lineColor', label: 'Header/Footer line color', detail: 'Header/footer separator line color as a hex code, default #b3b3b3', type: 'string', def: '#b3b3b3', pattern: HEX_COLOR, patternHint: 'a hex color, e.g. #b3b3b3' },
];

/** Looks up a `pdf` key's spec. */
export function pdfSpec(key: string): MetadataSettingKey | undefined {
  return specForKey(PDF_SETTING_KEYS, key);
}

/**
 * Returns an error message when `value` is not valid for a `pdf` key, else `null`.
 * Mirrors the checks in `Calcpad.Highlighter`'s `PdfSettingsDto.Validate`.
 */
export function validatePdfValue(key: string, value: string | number | boolean): string | null {
  return validateCatalogValue(PDF_SETTING_KEYS, key, value);
}

// Sourced from PDF_SETTING_KEYS so the literals aren't hand-copied in both files.
export const DEFAULT_PDF_SETTINGS: Readonly<PdfSettings> = PDF_SETTING_KEYS.reduce(
  (defaults, spec) => ({ ...defaults, [spec.key]: spec.def }),
  {} as Record<string, unknown>,
) as Readonly<PdfSettings>;

/**
 * Defaults filled in for whatever `stored` doesn't set. A stored `documentTitle` is dropped:
 * the title is per file now (its file info), and one host-wide title never fit every file.
 */
export function resolveStoredPdfSettings(stored: Partial<PdfSettings> | null | undefined): PdfSettings {
  const { documentTitle: _hostWideTitle, ...rest } = stored ?? {};
  return { ...DEFAULT_PDF_SETTINGS, ...rest };
}

/** File details a custom header or footer can print. */
export interface PdfFileDetails {
  info: FileInfo | null;
  /** With its extension. */
  fileName: string;
}

export function hasCustomPdfBand(settings: Partial<DocumentPdfSettings> | undefined): boolean {
  return Array.isArray(settings?.header?.items) || Array.isArray(settings?.footer?.items);
}

/**
 * The PDF options an export should use: `stored` with `documentOverrides` layered over
 * it key by key, titled `documentTitle` (see `pdfDocumentTitle`). With a custom band,
 * `properties` also carries `file`'s details, which win over same-named properties.
 */
export function resolveEffectivePdfSettings(
  stored: Partial<PdfSettings> | null | undefined,
  documentOverrides: Partial<DocumentPdfSettings> | undefined,
  documentTitle: string,
  file?: PdfFileDetails,
): DocumentPdfSettings {
  const options: DocumentPdfSettings = { ...resolveStoredPdfSettings(stored), ...documentOverrides, documentTitle };
  if (!hasCustomPdfBand(options)) return options;

  const own = Object.entries(options.properties ?? {}).filter(([name]) => !isReservedPdfName(name));
  const builtIns = [
    ...FILE_INFO_FIELDS.map(field => [field, file?.info?.[field] ?? '']),
    ['fileName', file?.fileName ?? ''],
    ['title', documentTitle],
  ];
  return { ...options, properties: Object.fromEntries([...own, ...builtIns]) };
}

// ── Header and footer catalogs ─────────────────────────────

export interface PdfFieldSpec {
  name: string;
  label: string;
  detail: string;
}

/** Built-in `{{fields}}`. Their names are reserved, in any case. */
export const PDF_FIELDS: readonly PdfFieldSpec[] = [
  { name: 'page', label: 'Page number', detail: 'Current page' },
  { name: 'pages', label: 'Page count', detail: 'Total number of pages' },
  { name: 'date', label: 'Current date', detail: 'Export time, in the timestamp format' },
  { name: 'fileName', label: 'File name', detail: 'Name of the CalcpadCE file' },
  { name: 'title', label: 'Title', detail: "The file's Info title, else its name" },
  { name: 'project', label: 'Project', detail: 'From File Info' },
  { name: 'author', label: 'Author', detail: 'From File Info' },
  { name: 'createdAt', label: 'Created', detail: 'From File Info' },
  { name: 'lastUpdatedBy', label: 'Last updated by', detail: 'From File Info' },
  { name: 'lastUpdatedAt', label: 'Last updated', detail: 'From File Info' },
  { name: 'reviewedBy', label: 'Reviewed by', detail: 'From File Info' },
  { name: 'reviewedAt', label: 'Reviewed', detail: 'From File Info' },
  { name: 'programVersion', label: 'Program version', detail: 'Version that last saved the file' },
];

export function isReservedPdfName(name: string): boolean {
  const lower = name.toLowerCase();
  return PDF_FIELDS.some(f => f.name.toLowerCase() === lower);
}

const NO_PADDING = { paddingTop: '0pt', paddingRight: '0pt', paddingBottom: '0pt', paddingLeft: '0pt' };

export const PDF_BAND_DEFAULTS: Readonly<Record<PdfBandName, Readonly<Record<string, string>>>> = {
  header: { style: '', ...NO_PADDING, paddingTop: '20pt' },
  footer: { style: '', ...NO_PADDING, paddingBottom: '20pt' },
};

// ── Validation ─────────────────────────────────────────────

export interface PdfValidationError {
  /** E.g. `header.items[0].x`. */
  path: string;
  message: string;
}

// Mirrors Calcpad.Highlighter's PdfFields.
const PROPERTY_NAME = /^[\p{L}\p{N}_.-]+(?: +[\p{L}\p{N}_.-]+)*$/u;
const PDF_FIELD = /\{\{\s*([^{}:\s](?:[^{}:]*?[^{}:\s])?)\s*(?::[^{}]*)?\}\}/g;

function checkKeys(
  catalog: MetadataSettingKey[],
  object: Record<string, unknown>,
  prefix: string,
  errors: PdfValidationError[],
): void {
  for (const spec of catalog) {
    const value = object[spec.key];
    if (value === undefined || value === null) continue;
    const path = prefix + spec.key;
    const expected = spec.type === 'boolean' ? 'boolean' : 'string';
    if (typeof value !== expected) {
      errors.push({ path, message: `${spec.label} must be ${expected === 'boolean' ? 'true or false' : 'text'}` });
      continue;
    }
    // Enums ignore case, as the backend does.
    const message = validateCatalogValue(catalog, spec.key,
      spec.type === 'enum' ? (value as string).toLowerCase() : value as string | boolean);
    if (message) errors.push({ path, message });
  }
}

function checkBand(band: unknown, name: PdfBandName, known: Set<string>, errors: PdfValidationError[]): void {
  if (!isPlainObject(band)) {
    errors.push({ path: name, message: `'${name}' must be an object` });
    return;
  }
  checkKeys(PDF_BAND_KEYS, band, `${name}.`, errors);
  if (band.items === undefined || band.items === null) return;
  if (!Array.isArray(band.items)) {
    errors.push({ path: `${name}.items`, message: "'items' must be a list" });
    return;
  }
  band.items.forEach((item: unknown, index) => {
    const path = `${name}.items[${index}]`;
    if (!isPlainObject(item)) {
      errors.push({ path, message: 'Each item must be an object' });
      return;
    }
    checkKeys(PDF_ITEM_KEYS, item, `${path}.`, errors);
    if (String(item.position).toLowerCase() === 'absolute') {
      for (const key of ['x', 'y']) {
        if (item[key] == null)
          errors.push({ path: `${path}.${key}`, message: `An absolute item needs '${key}'` });
      }
    }
    if (typeof item.text !== 'string') return;
    for (const [, field] of item.text.matchAll(PDF_FIELD)) {
      if (!known.has(field.toLowerCase()))
        errors.push({ path: `${path}.text`, message: `Unknown field '${field}'` });
    }
  });
}

/**
 * Errors in one `pdf` object. Pass the property names the document's other comments
 * define, so their `{{fields}}` aren't reported as unknown. Unrecognized keys are ignored.
 */
export function validatePdfSettings(pdf: unknown, propertyNames: Iterable<string> = []): PdfValidationError[] {
  if (!isPlainObject(pdf)) return [{ path: '', message: "'pdf' must be an object" }];
  const errors: PdfValidationError[] = [];
  const known = new Set([...PDF_FIELDS.map(f => f.name), ...propertyNames].map(n => n.toLowerCase()));

  for (const spec of PDF_SETTING_KEYS) {
    const value = pdf[spec.key];
    if (value === undefined || value === null) continue;
    if (typeof value !== (spec.type === 'boolean' ? 'boolean' : 'string')) {
      errors.push({ path: spec.key, message: `${spec.label} must be ${spec.type === 'boolean' ? 'true or false' : 'text'}` });
      continue;
    }
    const message = validatePdfValue(spec.key,
      spec.type === 'enum' ? spec.options?.find(o => o.value.toLowerCase() === String(value).toLowerCase())?.value ?? String(value) : value as string | boolean);
    if (message) errors.push({ path: spec.key, message });
  }

  if (pdf.properties !== undefined && pdf.properties !== null) {
    if (!isPlainObject(pdf.properties)) errors.push({ path: 'properties', message: "'properties' must be an object" });
    else for (const [name, value] of Object.entries(pdf.properties)) {
      const path = `properties.${name}`;
      known.add(name.toLowerCase());
      if (isReservedPdfName(name)) errors.push({ path, message: `'${name}' is a reserved name` });
      else if (!PROPERTY_NAME.test(name))
        errors.push({ path, message: 'Names may use letters, digits, "_", "-", ".", and spaces inside' });
      if (value !== null && !['string', 'number', 'boolean'].includes(typeof value))
        errors.push({ path, message: `'${name}' must be text, a number, or true/false` });
    }
  }

  for (const band of ['header', 'footer'] as const)
    if (pdf[band] !== undefined && pdf[band] !== null) checkBand(pdf[band], band, known, errors);
  return errors;
}

/** A new custom band laid out like the built-in one. */
export function starterPdfBand(
  band: PdfBandName,
  settings: Partial<Pick<PdfSettings, 'showTitle' | 'showDate' | 'showPageNumbers'>> = {},
): PdfBand {
  const items: PdfBandItem[] = [];
  if (band === 'header') {
    if (settings.showTitle ?? true) items.push({ text: '{{title}}', position: 'left' });
    if (settings.showDate ?? true) items.push({ text: '{{date}}', position: 'right' });
  } else if (settings.showPageNumbers ?? true) {
    items.push({ text: 'Page {{page}} of {{pages}}', position: 'right' });
  }
  return { items };
}
