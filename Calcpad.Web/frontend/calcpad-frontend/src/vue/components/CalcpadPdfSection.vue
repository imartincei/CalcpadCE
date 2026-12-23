<template>
  <div class="pdf-section">
    <p v-if="!hasDocument" class="note">{{ t('No document is open.') }}</p>
    <template v-else-if="draft">
      <div v-if="comments.length > 1" class="pdf-field">
        <label :for="id + 'comment'">{{ t('Comment to edit') }}</label>
        <select :id="id + 'comment'" :value="draft.ref?.line" :disabled="dirty" @change="pick">
          <option v-for="c in comments" :key="c.line" :value="c.line">{{ t('Line {n}', { n: c.line + 1 }) }}</option>
        </select>
        <p v-if="dirty" class="note">{{ t('Apply or Reset before editing another comment.') }}</p>
      </div>
      <template v-if="!stale">
      <p v-if="draft.ref" class="note">
        {{ t('Editing the pdf comment on') }}
        <button class="link-button" :title="t('Go to this line')" @click="goToLine(draft.ref.line + 1)">{{ t('Line {n}', { n: draft.ref.line + 1 }) }}</button>
      </p>
      <p v-else-if="insertLine !== null" class="note">{{ t('This document has no pdf comment. Apply will create one at line {n}.', { n: insertLine + 1 }) }}</p>
      <p v-else class="note">{{ t('This document has no pdf comment. Apply will create one at the cursor.') }}</p>
      </template>

      <p v-if="stale" class="warning" role="alert">{{ t('The comment changed or was removed in the file. Your edits are kept here; Reset to load the file again.') }}</p>
      <p v-else-if="dirty && cursorLine !== null && cursorLine !== draft.ref?.line" class="note">
        {{ t('The cursor is on the pdf comment at line {n}. Apply or Reset to edit it.', { n: cursorLine + 1 }) }}
      </p>

      <p v-if="invalidJson" class="warning">{{ t('This comment contains invalid JSON. Fix it in the CalcpadCE file to edit it here.') }}</p>
      <template v-else>
        <p v-if="selected?.malformed" class="warning">{{ t("This comment's pdf value is not an object. Applying will replace it.") }}</p>

        <div v-show="rowVisible('page')" class="pdf-group">
          <h4 class="pdf-title"><CalcpadSearchHighlight :text="t('Page setup')" :query="query" /></h4>
          <p class="note">{{ t('Overrides the PDF defaults on the Settings tab, key by key.') }}</p>
          <div v-for="spec in pageRows" :key="spec.key">
            <div class="pdf-row">
              <select :aria-label="t('PDF setting')" :value="spec.key" @change="changeKey(spec.key, $event)">
                <option v-for="s in PDF_SETTING_KEYS" :key="s.key" :value="s.key" :disabled="s.key !== spec.key && s.key in draft.pdf" :title="describePdfKey(s, t)">{{ t(s.label) }}</option>
              </select>
              <select
                v-if="spec.type === 'boolean'"
                :aria-label="t(spec.label)"
                :value="String(draft.pdf[spec.key])"
                @change="draft.pdf[spec.key] = ($event.target as HTMLSelectElement).value === 'true'"
              >
                <option value="true">{{ t('On') }}</option>
                <option value="false">{{ t('Off') }}</option>
              </select>
              <select
                v-else-if="spec.type === 'enum'"
                :aria-label="t(spec.label)"
                :value="enumValue(spec)"
                @change="draft.pdf[spec.key] = ($event.target as HTMLSelectElement).value"
              >
                <option v-for="o in spec.options" :key="o.value" :value="o.value">{{ t(o.label) }}</option>
              </select>
              <input
                v-else
                type="text"
                :aria-label="t(spec.label)"
                :title="describePdfKey(spec, t)"
                :class="{ 'input-invalid': !!errors[spec.key] }"
                :value="formatPdfValue(draft.pdf[spec.key])"
                @input="draft.pdf[spec.key] = ($event.target as HTMLInputElement).value"
              />
              <button class="icon" :title="t('Remove')" :aria-label="t('Remove {name}', { name: t(spec.label) })" @click="delete draft.pdf[spec.key]">✕</button>
            </div>
            <p v-if="errors[spec.key]" class="setting-error">{{ translate(errors[spec.key]) }}</p>
            <CalcpadPdfOverridden :line="overrides[spec.key]" @go-to-line="goToLine" />
          </div>
          <div v-if="unusedKeys.length" class="pdf-row">
            <select :aria-label="t('Add PDF setting')" value="" @change="addKey">
              <option value="">{{ t('+ Add PDF setting') }}</option>
              <option v-for="s in unusedKeys" :key="s.key" :value="s.key" :title="describePdfKey(s, t)">{{ t(s.label) }}</option>
            </select>
          </div>
        </div>

        <div v-show="rowVisible('properties')" class="pdf-group">
          <h4 class="pdf-title"><CalcpadSearchHighlight :text="t('Custom properties')" :query="query" /></h4>
          <p class="note">{{ t('Named values the header and footer can print as {example}.', { example: '\{\{name\}\}' }) }}</p>
          <p v-if="errors.properties" class="setting-error">{{ translate(errors.properties) }}</p>
          <div v-for="(row, i) in draft.properties" :key="i">
            <div class="pdf-row">
              <input v-model="row.name" type="text" :aria-label="t('Property name')" :placeholder="t('Name')" :class="{ 'input-invalid': rowErrors.has(i) }" />
              <input
                type="text"
                :aria-label="t('Property value')"
                :placeholder="t('Value')"
                :value="formatPdfValue(row.value)"
                @input="row.value = ($event.target as HTMLInputElement).value"
              />
              <button class="icon" :title="t('Remove')" :aria-label="t('Remove {name}', { name: row.name })" @click="draft.properties.splice(i, 1)">✕</button>
            </div>
            <p v-if="rowErrors.has(i)" class="setting-error">{{ translate(rowErrors.get(i)!) }}</p>
            <CalcpadPdfOverridden :line="propertyOverride(row.name)" @go-to-line="goToLine" />
          </div>
          <button class="tertiary" @click="draft.properties.push({ name: '', value: '' })">{{ t('+ Add property') }}</button>
        </div>

        <p v-show="rowVisible('header') || rowVisible('footer')" class="note">{{ t('The page margins position the header and footer, and must leave room for them.') }}</p>
        <CalcpadPdfBandEditor
          v-for="band in BANDS"
          v-show="rowVisible(band)"
          :key="band"
          :band="band"
          :pdf="draft.pdf"
          :saved-band="savedPdf[band]"
          :custom-elsewhere="customElsewhere(band)"
          :starter-settings="starterSettings"
          :errors="errors"
          :property-names="propertyNames"
          :overrides="overrides"
          :query="query"
          @go-to-line="goToLine"
        />

        <p v-if="hasErrors" class="setting-error">{{ t('Fix the highlighted fields before applying.') }}</p>
      </template>

      <p v-if="failure" class="warning" role="alert">{{ failureText }}</p>
      <p v-if="dirty && !stale" class="pending">{{ t('Apply to save your changes, Reset to revert them.') }}</p>
      <div class="actions">
        <button :disabled="!canApply" @click="apply">{{ t('Apply') }}</button>
        <button class="secondary" :disabled="!dirty && !stale" @click="reset">{{ t('Reset') }}</button>
      </div>
    </template>
  </div>
</template>

<script setup lang="ts">
import { isPlainObject } from '../../types/catalog'
import { useI18n } from 'vue-i18n'
import { computed, onBeforeUnmount, ref, useId, watch } from 'vue'
import CalcpadSearchHighlight from './CalcpadSearchHighlight.vue'
import CalcpadPdfBandEditor from './CalcpadPdfBandEditor.vue'
import CalcpadPdfOverridden from './CalcpadPdfOverridden.vue'
import { PDF_SETTING_KEYS, validatePdfSettings } from '../../types/pdf-settings'
import type { PdfBandName, PdfSettings } from '../../types/pdf-settings'
import type { MetadataSettingKey } from '../../types/catalog'
import { pdfCommentExportValues } from '../../text/metadata-comment'
import { canonicalPdfKeys } from '../../services/pdf-comment'
import type { PdfComment, PdfCommentRef, PdfEditPlan } from '../../services/pdf-comment'
import { getPdfDraft, setPdfDraft, clearPdfDraft, metadataDraftDiscarded } from '../metadata-drafts'
import {
  clonePlain, describePdfKey, draftPdf, draftState, formatPdfValue, isPdfWarning, newPdfDraft, propertyRowErrors,
  isDraftApplied, stableJson, translatePdfError,
} from '../pdf-draft'
import type { PdfDraft, PdfObject } from '../pdf-draft'

export interface PdfApplyResult {
  docKey: string
  status: PdfEditPlan['status'] | 'unavailable'
  /** 0-based line of the edited or created comment. */
  line: number | null
}

const { t } = useI18n()

interface Props {
  comments?: PdfComment[]
  /** The document's merged `pdf` settings. */
  documentSettings?: PdfObject
  storedSettings?: Partial<PdfSettings>
  hasDocument?: boolean
  /** Document `comments` came from, so an unapplied draft stays with it. */
  docKey?: string
  /** Opening line of the pdf comment under the cursor. */
  cursorLine?: number | null
  /** Where Apply would create a comment. */
  insertLine?: number | null
  result?: PdfApplyResult | null
  query?: string
  rowVisible?: (key: string) => boolean
}

const props = withDefaults(defineProps<Props>(), {
  comments: () => [],
  documentSettings: () => ({}),
  storedSettings: () => ({}),
  hasDocument: false,
  docKey: '',
  cursorLine: null,
  insertLine: null,
  result: null,
  query: '',
  rowVisible: () => true,
})

const emit = defineEmits<{
  'update': [payload: { docKey: string; ref: PdfCommentRef | null; pdf: PdfObject }]
  'go-to-line': [line: number]
  'draft-dirty': [payload: { docKey: string; dirty: boolean }]
}>()

const BANDS: PdfBandName[] = ['header', 'footer']
const id = useId()

const draft = ref<PdfDraft | null>(null)
const failure = ref<PdfApplyResult['status'] | ''>('')
let boundDocKey = props.docKey

const dirty = computed(() => !!draft.value && draftState(draft.value) !== draft.value.baseline)

const byLine = (line: number | null | undefined) => props.comments.find(c => c.line === line)
const sameData = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b)
const selected = computed(() => byLine(draft.value?.ref?.line) ?? null)
const invalidJson = computed(() => !!selected.value && !selected.value.data)
const savedPdf = computed<PdfObject>(() => {
  const pdf = canonicalPdfKeys(draft.value?.ref?.data?.pdf)
  return isPlainObject(pdf) ? pdf : {}
})

/** The draft's comment is no longer in the file as it was. */
const stale = computed(() => {
  if (!dirty.value) return false
  const bound = draft.value!.ref
  if (!bound) return props.comments.length > 0
  return !props.comments.some(c => sameData(c.data, bound.data))
})

function load(comment: PdfComment | null) {
  failure.value = ''
  draft.value = props.hasDocument ? newPdfDraft(comment) : null
}

/** The comment a clean form should show: the one it shows now, else the cursor's, else the last. */
function preferred(): PdfComment | null {
  const bound = draft.value?.ref
  const matches = bound ? props.comments.filter(c => sameData(c.data, bound.data)) : []
  return matches.find(c => c.line === bound!.line) ?? matches[0]
    ?? byLine(bound?.line) ?? byLine(props.cursorLine) ?? props.comments[props.comments.length - 1] ?? null
}

function follow() {
  const next = preferred()
  const bound = draft.value?.ref
  if (draft.value && (next
    ? bound?.line === next.line && sameData(bound.data, next.data)
    : !bound)) return
  load(next)
}

/** Keeps a dirty draft on its comment as lines move or its other keys change. */
function reanchor() {
  const current = draft.value!
  const bound = current.ref
  if (!bound) return
  const matches = props.comments.filter(c => sameData(c.data, bound.data))
  if (matches.length === 1) bound.line = matches[0].line
  else if (!matches.length) {
    const at = byLine(bound.line)
    if (at?.data && stableJson(at.data.pdf) === stableJson(bound.data?.pdf)) bound.data = clonePlain(at.data)
  }
}

// The host prompts before closing a document with an unapplied form.
function reportDirty(docKey: string, value: boolean) {
  if (docKey) emit('draft-dirty', { docKey, dirty: value })
}

watch(dirty, value => reportDirty(boundDocKey, value))

function stash() {
  if (!boundDocKey || !draft.value) return
  if (dirty.value) setPdfDraft(boundDocKey, clonePlain(draft.value))
  else clearPdfDraft(boundDocKey)
  reportDirty(boundDocKey, dirty.value)
}

function bind() {
  boundDocKey = props.docKey
  failure.value = ''
  const parked = getPdfDraft(boundDocKey)
  if (parked && !isDraftApplied(parked, props.comments) && props.hasDocument) {
    draft.value = clonePlain(parked)
    reanchor()
  } else {
    draft.value = null
    follow()
  }
  reportDirty(boundDocKey, dirty.value)
}

bind()

watch(() => [props.docKey, props.comments, props.hasDocument] as const, ([docKey]) => {
  if (docKey !== boundDocKey) {
    stash()
    bind()
  } else if (!props.hasDocument) draft.value = null
  else if (dirty.value) reanchor()
  else follow()
})

watch(() => props.cursorLine, line => {
  const comment = byLine(line)
  if (comment && !dirty.value && comment.line !== draft.value?.ref?.line) load(comment)
})

watch(() => props.result, result => {
  if (!result || result.docKey !== boundDocKey) return
  if (result.status !== 'ok') {
    failure.value = result.status
    return
  }
  clearPdfDraft(boundDocKey)
  load(byLine(result.line) ?? props.comments[props.comments.length - 1] ?? null)
})

// The host drops a document's draft when its file closes.
watch(metadataDraftDiscarded, ({ docKey }) => {
  if (docKey && docKey === boundDocKey) reset()
})

onBeforeUnmount(stash)

function pick(event: Event) {
  const comment = byLine(Number((event.target as HTMLSelectElement).value))
  if (comment) load(comment)
}

function goToLine(line: number) {
  emit('go-to-line', line)
}

// ── Page setup ─────────────────────────────────────────────

const pageRows = computed(() => Object.keys(draft.value?.pdf ?? {})
  .map(key => PDF_SETTING_KEYS.find(s => s.key === key))
  .filter((s): s is MetadataSettingKey => !!s))
const unusedKeys = computed(() => PDF_SETTING_KEYS.filter(s => !(s.key in (draft.value?.pdf ?? {}))))

const enumValue = (spec: MetadataSettingKey) => {
  const value = String(draft.value!.pdf[spec.key]).toLowerCase()
  return spec.options?.find(o => o.value.toLowerCase() === value)?.value ?? ''
}

function addKey(event: Event) {
  const select = event.target as HTMLSelectElement
  const spec = PDF_SETTING_KEYS.find(s => s.key === select.value)
  select.value = ''
  if (spec) draft.value!.pdf[spec.key] = spec.def
}

function changeKey(from: string, event: Event) {
  const spec = PDF_SETTING_KEYS.find(s => s.key === (event.target as HTMLSelectElement).value)
  if (!spec || spec.key === from) return
  delete draft.value!.pdf[from]
  draft.value!.pdf[spec.key] = spec.def
}

// ── Validation and derived values ──────────────────────────

const documentPropertyNames = computed(() => Object.keys(
  (props.documentSettings.properties ?? {}) as Record<string, string>))

const propertyNames = computed(() => {
  const names = new Map<string, string>()
  const others = props.comments.filter(c => c.line !== draft.value?.ref?.line)
    .flatMap(c => Object.keys((pdfCommentExportValues(c.pdf).properties ?? {}) as object))
  for (const name of [...others, ...(draft.value?.properties.map(r => r.name) ?? [])])
    if (name !== '') names.set(name.toLowerCase(), name)
  return [...names.values()]
})

const rowErrors = computed(() => propertyRowErrors(draft.value?.properties ?? []))

const validation = computed(() => draft.value
  ? validatePdfSettings(draft.value.pdf,
    [...documentPropertyNames.value, ...draft.value.properties.map(r => r.name)])
  : [])
const errors = computed<Record<string, string>>(() =>
  Object.fromEntries(validation.value.map(e => [e.path, e.message])))
const hasErrors = computed(() => !invalidJson.value
  && (rowErrors.value.size > 0 || validation.value.some(e => !isPdfWarning(e))))
const translate = (message: string) => translatePdfError(message, t)

const overrides = computed<Record<string, number>>(() => Object.fromEntries(
  (selected.value?.settings ?? [])
    .filter(s => s.overriddenBy !== null)
    .map(s => [s.path, s.overriddenBy!])))

const propertyOverride = (name: string) => selected.value?.settings
  .find(s => s.path.toLowerCase() === `properties.${name}`.toLowerCase())?.overriddenBy

const customElsewhere = (band: PdfBandName) => props.comments
  .some(c => c.line !== draft.value?.ref?.line && Array.isArray((pdfCommentExportValues(c.pdf)[band] as PdfObject | undefined)?.items))

const starterSettings = computed(() =>
  ({ ...props.storedSettings, ...props.documentSettings, ...draft.value?.pdf }) as Partial<PdfSettings>)

// ── Apply and Reset ────────────────────────────────────────

const canApply = computed(() => dirty.value && !stale.value && !hasErrors.value && !invalidJson.value)

const failureText = computed(() => {
  switch (failure.value) {
    case 'changed': return t('Not applied: the comment changed in the file. Your edits are kept.')
    case 'ambiguous': return t('Not applied: several comments match this one. Your edits are kept.')
    case 'malformed': return t('Not applied: the comment contains invalid JSON. Your edits are kept.')
    default: return t('Not applied: this document cannot be edited. Your edits are kept.')
  }
})

function apply() {
  if (!canApply.value) return
  failure.value = ''
  emit('update', { docKey: boundDocKey, ref: clonePlain(draft.value!.ref), pdf: draftPdf(draft.value!) })
}

function reset() {
  clearPdfDraft(boundDocKey)
  const bound = draft.value?.ref
  draft.value = null
  load(byLine(bound?.line) ?? byLine(props.cursorLine) ?? props.comments[props.comments.length - 1] ?? null)
}
</script>

<style scoped src="../styles/pdf-section.css"></style>
<style scoped>
.actions {
  display: flex;
  gap: 8px;
  margin-top: 8px;
}

.pending {
  margin: 8px 0 0 0;
  color: var(--vscode-editorWarning-foreground, #cca700);
  font-style: italic;
}
</style>
