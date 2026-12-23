<template>
  <div class="item-card" role="group" :aria-label="t('Item {n}', { n: index + 1 })">
    <div class="item-header">
      <span class="item-title">{{ t('Item {n}', { n: index + 1 }) }}</span>
      <button class="icon" data-move="-1" :disabled="index === 0" :title="t('Move up')" :aria-label="t('Move up')" @click="emit('move', -1)">↑</button>
      <button class="icon" data-move="1" :disabled="index === count - 1" :title="t('Move down')" :aria-label="t('Move down')" @click="emit('move', 1)">↓</button>
      <button class="icon" :title="t('Remove')" :aria-label="t('Remove')" @click="emit('remove')">✕</button>
    </div>

    <p v-if="!item" class="setting-error">{{ message('') }}</p>
    <template v-else>
      <div class="pdf-field">
        <label :for="id + 'text'">{{ t('Text') }}</label>
        <textarea
          :id="id + 'text'"
          ref="textArea"
          rows="2"
          :class="{ 'input-invalid': isError('text') }"
          :value="text('text')"
          @input="setText('text', $event)"
        ></textarea>
        <p v-if="errors.text" :class="isError('text') ? 'setting-error' : 'setting-warning'">{{ message('text') }}</p>
        <div class="pdf-row">
          <select :aria-label="t('Insert field')" value="" @change="insertField">
            <option value="">{{ t('Insert field…') }}</option>
            <optgroup :label="t('Built-in')">
              <option v-for="f in PDF_FIELDS" :key="f.name" :value="f.name" :title="t(f.detail)">{{ t(f.label) }}</option>
            </optgroup>
            <optgroup v-if="propertyNames.length" :label="t('Custom properties')">
              <option v-for="name in propertyNames" :key="name" :value="name">{{ name }}</option>
            </optgroup>
          </select>
        </div>
      </div>

      <div class="pdf-grid">
        <div class="pdf-field">
          <label :for="id + 'position'">{{ t('Position') }}</label>
          <select :id="id + 'position'" :class="{ 'input-invalid': isError('position') }" :value="position" @change="setPosition">
            <option v-for="o in options('position')" :key="o.value" :value="o.value">{{ t(o.label) }}</option>
          </select>
          <p v-if="errors.position" class="setting-error">{{ message('position') }}</p>
        </div>
        <div class="pdf-field">
          <label :for="id + 'align'">{{ t('Alignment') }}</label>
          <select :id="id + 'align'" :class="{ 'input-invalid': isError('align') }" :value="text('align').toLowerCase()" @change="setText('align', $event)">
            <option value="">{{ t('Default for the position') }}</option>
            <option v-for="o in options('align')" :key="o.value" :value="o.value">{{ t(o.label) }}</option>
          </select>
          <p v-if="errors.align" class="setting-error">{{ message('align') }}</p>
        </div>
        <template v-for="key in ['x', 'y']" :key="key">
          <div v-if="position === 'absolute' || errors[key]" class="pdf-field">
            <label :for="id + key">{{ key.toUpperCase() }}</label>
            <input
              :id="id + key"
              type="text"
              :class="{ 'input-invalid': isError(key) }"
              :value="text(key)"
              :title="describePdfKey(spec(key), t)"
              :placeholder="key === 'x' ? '50%' : '0.3in'"
              @input="setText(key, $event)"
            />
            <p v-if="errors[key]" class="setting-error">{{ message(key) }}</p>
          </div>
        </template>
        <div v-for="key in ['maxWidth', 'style']" :key="key" class="pdf-field">
          <label :for="id + key">{{ t(spec(key).label) }}</label>
          <input
            :id="id + key"
            type="text"
            :class="{ 'input-invalid': isError(key) }"
            :value="text(key)"
            :title="describePdfKey(spec(key), t)"
            @input="setText(key, $event)"
          />
          <p v-if="errors[key]" class="setting-error">{{ message(key) }}</p>
        </div>
      </div>

      <label class="check">
        <input type="checkbox" :checked="item.wrap !== false" @change="setWrap" />
        {{ t('Wrap long text') }}
      </label>
      <p v-if="errors.wrap" class="setting-error">{{ message('wrap') }}</p>
    </template>
  </div>
</template>

<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed, nextTick, ref } from 'vue'
import { PDF_FIELDS, PDF_ITEM_KEYS } from '../../types/pdf-settings'
import { describePdfKey, formatPdfValue, isPdfWarning, translatePdfError } from '../pdf-draft'
import type { PdfObject } from '../pdf-draft'

const { t } = useI18n()

const props = defineProps<{
  /** Null for a list entry that is not an object. */
  item: PdfObject | null
  index: number
  count: number
  /** E.g. `header.items[0]`. */
  path: string
  /** Unique prefix for control ids. */
  id: string
  allErrors: Record<string, string>
  propertyNames: string[]
}>()

const emit = defineEmits<{ move: [by: number]; remove: [] }>()

const errors = computed<Record<string, string>>(() => Object.fromEntries(
  ['text', 'position', 'align', 'x', 'y', 'wrap', 'maxWidth', 'style']
    .map(key => [key, props.allErrors[`${props.path}.${key}`]])
    .filter(([, value]) => value !== undefined)))

const message = (key: string) => translatePdfError(props.allErrors[key ? `${props.path}.${key}` : props.path] ?? '', t)
const isError = (key: string) => !!errors.value[key] && !isPdfWarning({ path: key, message: errors.value[key] })
const spec = (key: string) => PDF_ITEM_KEYS.find(s => s.key === key)!
const options = (key: string) => spec(key).options ?? []
const text = (key: string) => formatPdfValue(props.item?.[key])
const position = computed(() => text('position').toLowerCase() || 'left')

function assign(key: string, value: string) {
  const item = props.item!
  if (value === '') delete item[key]
  else item[key] = value
}

function setText(key: string, event: Event) {
  assign(key, (event.target as HTMLInputElement).value)
}

function setPosition(event: Event) {
  assign('position', (event.target as HTMLSelectElement).value)
}

function setWrap(event: Event) {
  const item = props.item!
  if ((event.target as HTMLInputElement).checked) delete item.wrap
  else item.wrap = false
}

const textArea = ref<HTMLTextAreaElement | null>(null)

function insertField(event: Event) {
  const select = event.target as HTMLSelectElement
  const name = select.value
  select.value = ''
  const area = textArea.value
  if (!name || !area) return
  const field = `{{${name}}}`
  const start = area.selectionStart
  const value = area.value.slice(0, start) + field + area.value.slice(area.selectionEnd)
  assign('text', value)
  void nextTick(() => {
    area.focus()
    area.setSelectionRange(start + field.length, start + field.length)
  })
}
</script>

<style scoped src="../styles/pdf-section.css"></style>
<style scoped>
.item-card {
  border: 1px solid var(--vscode-panel-border);
  border-radius: 4px;
  padding: 8px;
  margin-bottom: 8px;
}

.item-header {
  display: flex;
  align-items: center;
  gap: 2px;
  margin-bottom: 4px;
}

.item-title {
  white-space: nowrap;
  flex: 1;
  font-weight: 600;
}

.item-header button:disabled {
  opacity: 0.4;
  cursor: default;
}
</style>
