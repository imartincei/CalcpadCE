<template>
  <div ref="root" class="pdf-group">
    <h4 class="pdf-title"><CalcpadSearchHighlight :text="title" :query="query" /></h4>
    <label class="check">
      <input type="checkbox" :checked="custom" @change="toggleCustom" />
      {{ band === 'header' ? t('Use custom header') : t('Use custom footer') }}
    </label>
    <p v-if="!custom && customElsewhere" class="note">{{ t('Another pdf comment sets these items, so the settings below still apply.') }}</p>
    <p v-if="bandError('')" class="setting-error">{{ bandError('') }}</p>
    <p v-if="bandError('items')" class="setting-error">{{ bandError('items') }}</p>
    <CalcpadPdfOverridden :line="overrides[band + '.items']" @go-to-line="emit('go-to-line', $event)" />

    <template v-if="showKeys">
      <div class="pdf-grid">
        <div v-for="spec in PDF_BAND_KEYS" :key="spec.key" class="pdf-field" :class="{ wide: spec.key === 'style' }">
          <label :for="id + spec.key">{{ t(spec.label) }}</label>
          <input
            :id="id + spec.key"
            type="text"
            :class="{ 'input-invalid': !!bandError(spec.key) }"
            :value="formatPdfValue(object?.[spec.key])"
            :placeholder="PDF_BAND_DEFAULTS[band][spec.key]"
            :title="describePdfKey(spec, t)"
            @input="setKey(spec.key, $event)"
          />
          <p v-if="bandError(spec.key)" class="setting-error">{{ bandError(spec.key) }}</p>
          <CalcpadPdfOverridden :line="overrides[band + '.' + spec.key]" @go-to-line="emit('go-to-line', $event)" />
        </div>
      </div>
    </template>

    <template v-if="custom">
      <p v-if="!items.length" class="note">{{ t('No items, so this band prints blank.') }}</p>
      <CalcpadPdfItemCard
        v-for="(item, i) in items"
        :key="itemKey(item, i)"
        :item="isPlainObject(item) ? item : null"
        :index="i"
        :count="items.length"
        :path="`${band}.items[${i}]`"
        :id="`${id}${itemKey(item, i)}-`"
        :all-errors="errors"
        :property-names="propertyNames"
        @move="by => move(i, by)"
        @remove="remove(i)"
      />
      <button ref="addButton" class="tertiary" @click="items.push({ text: '', position: 'left' })">{{ t('+ Add item') }}</button>
    </template>
  </div>
</template>

<script setup lang="ts">
import { isPlainObject } from '../../types/catalog'
import { useI18n } from 'vue-i18n'
import { computed, nextTick, ref, useId } from 'vue'
import CalcpadSearchHighlight from './CalcpadSearchHighlight.vue'
import CalcpadPdfItemCard from './CalcpadPdfItemCard.vue'
import CalcpadPdfOverridden from './CalcpadPdfOverridden.vue'
import { PDF_BAND_DEFAULTS, PDF_BAND_KEYS, starterPdfBand } from '../../types/pdf-settings'
import type { PdfBandName, PdfSettings } from '../../types/pdf-settings'
import { clonePlain, describePdfKey, formatPdfValue, translatePdfError } from '../pdf-draft'
import type { PdfObject } from '../pdf-draft'

const { t } = useI18n()

const props = defineProps<{
  band: PdfBandName
  /** The draft's `pdf` object, edited in place. */
  pdf: PdfObject
  /** The comment's saved band, whose items come back when the switch is turned on again. */
  savedBand: unknown
  /** Whether the document's other comments give this band items. */
  customElsewhere: boolean
  starterSettings: Partial<PdfSettings>
  errors: Record<string, string>
  propertyNames: string[]
  overrides: Record<string, number>
  query: string
}>()

const emit = defineEmits<{ 'go-to-line': [line: number] }>()

const id = useId()
const title = computed(() => props.band === 'header' ? t('Header') : t('Footer'))
const object = computed(() => {
  const value = props.pdf[props.band]
  return isPlainObject(value) ? value : null
})
const custom = computed(() => Array.isArray(object.value?.items))
const items = computed(() => (object.value?.items ?? []) as unknown[])
const showKeys = computed(() => custom.value || props.customElsewhere
  || PDF_BAND_KEYS.some(s => object.value?.[s.key] !== undefined))

const bandError = (key: string) => {
  const message = props.errors[key ? `${props.band}.${key}` : props.band]
  return message ? translatePdfError(message, t) : ''
}

/** Items of a switched-off band, per form object. */
const stash = new WeakMap<PdfObject, unknown[]>()

function ensureBand(): PdfObject {
  if (!object.value) props.pdf[props.band] = {}
  return object.value!
}

function toggleCustom(event: Event) {
  if ((event.target as HTMLInputElement).checked) {
    const saved = isPlainObject(props.savedBand) ? props.savedBand.items : undefined
    const next = stash.get(props.pdf)
      ?? (Array.isArray(saved) ? clonePlain(saved) : starterPdfBand(props.band, props.starterSettings).items!)
    ensureBand().items = next
  } else if (object.value) {
    stash.set(props.pdf, object.value.items as unknown[])
    delete object.value.items
    if (!Object.keys(object.value).length) delete props.pdf[props.band]
  }
}

function setKey(key: string, event: Event) {
  const value = (event.target as HTMLInputElement).value
  const target = ensureBand()
  if (value === '') delete target[key]
  else target[key] = value
  if (!Object.keys(target).length) delete props.pdf[props.band]
}

// Stable keys, so a moved card keeps its focus and caret.
const keys = new WeakMap<object, number>()
let nextKey = 0
function itemKey(item: unknown, index: number): string {
  if (!item || typeof item !== 'object') return `raw${index}`
  if (!keys.has(item)) keys.set(item, ++nextKey)
  return `item${keys.get(item)}`
}

const root = ref<HTMLElement | null>(null)
const addButton = ref<HTMLButtonElement | null>(null)
const card = (index: number) => root.value?.querySelectorAll('.item-card')[index]

// Removing or reordering cards drops keyboard focus to the body.
async function move(index: number, by: number) {
  const list = items.value
  const [item] = list.splice(index, 1)
  list.splice(index + by, 0, item)
  await nextTick()
  const button = (step: number) => card(index + by)?.querySelector<HTMLButtonElement>(`[data-move="${step}"]:not(:disabled)`)
  ;(button(by) ?? button(-by))?.focus()
}

async function remove(index: number) {
  items.value.splice(index, 1)
  await nextTick()
  const next = card(index)
  const target = next?.querySelector<HTMLElement>('textarea') ?? next?.querySelector<HTMLElement>('button:not(:disabled)')
  ;(target ?? addButton.value)?.focus()
}
</script>

<style scoped src="../styles/pdf-section.css"></style>
<style scoped>
.wide {
  grid-column: 1 / -1;
}
</style>
