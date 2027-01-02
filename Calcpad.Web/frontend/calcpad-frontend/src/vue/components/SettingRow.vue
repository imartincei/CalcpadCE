<template>
  <!-- A favorited row is also rendered into the Favorites section. -->
  <Teleport
    v-for="place in places"
    :key="place"
    defer
    :to="place === 'favorites' ? ctx.favoriteSlotSelector(id) : 'body'"
    :disabled="place === 'base'"
  >
    <div
      v-show="ctx.rowVisible(section, row)"
      :ref="place === 'favorites' ? setCopyEl : undefined"
      class="setting-row"
      :class="rowClass"
      :data-setting-id="id"
      :data-favorite-copy="place === 'favorites' ? '' : undefined"
    >
      <div class="setting-row-line">
        <div class="setting-row-main"><slot /></div>
        <div class="setting-row-actions">
          <button
            class="setting-row-action hotkey"
            :class="{ active: !!hotkey }"
            :title="hotkeyTitle"
            :aria-label="hotkeyTitle"
            @click="recordingIn = recordingIn === place ? null : place"
          >{{ hotkey ? formatHotkey(normalizeHotkey(hotkey) ?? hotkey) : '⌨' }}</button>
          <button
            class="setting-row-action star"
            :class="{ active: favorite }"
            :title="favorite ? t('Remove from Favorites') : t('Add to Favorites')"
            :aria-label="favorite ? t('Remove from Favorites') : t('Add to Favorites')"
            :aria-pressed="favorite"
            @click="ctx.toggleFavorite(id)"
          >{{ favorite ? '★' : '☆' }}</button>
        </div>
      </div>
      <HotkeyRecorder
        v-if="recordingIn === place"
        :binding-id="SETTING_KEYBINDING_PREFIX + id"
        :current="hotkey"
        :keybindings="ctx.keybindings()"
        :extra-reserved="ctx.extraReserved()"
        :label-for="ctx.labelFor"
        :hint="isToggleSetting(id) ? t('The hotkey turns this setting on and off.') : t('The hotkey opens this setting.')"
        @save="save"
        @cancel="recordingIn = null"
      />
    </div>
  </Teleport>
</template>

<script setup lang="ts">
import { computed, inject, onBeforeUnmount, ref } from 'vue'
import type { ComponentPublicInstance } from 'vue'
import { useI18n } from 'vue-i18n'
import HotkeyRecorder from './HotkeyRecorder.vue'
import { SETTING_ROW_CONTEXT } from './setting-row-context'
import { formatHotkey, normalizeHotkey } from '../../services/hotkeys'
import { SETTING_KEYBINDING_PREFIX } from '../../services/keybindings'
import { isToggleSetting } from '../../services/setting-actions'

const props = withDefaults(defineProps<{
  section: string
  row: string
  rowClass?: string
}>(), { rowClass: 'setting-group' })

const { t } = useI18n()
const ctx = inject(SETTING_ROW_CONTEXT)!
const id = computed(() => props.section + '.' + props.row)
const favorite = computed(() => ctx.isFavorite(id.value))
const hotkey = computed(() => ctx.hotkeyFor(id.value))
const places = computed(() => favorite.value ? ['base', 'favorites'] as const : ['base'] as const)
const recordingIn = ref<'base' | 'favorites' | null>(null)

// The copy's ids get a suffix so labels and id lookups still reach the original row.
const COPY_ID_SUFFIX = '--favorite'
const suffixIds = (root: Element) => {
  root.querySelectorAll('[id]').forEach(el => {
    if (!el.id.endsWith(COPY_ID_SUFFIX)) el.id += COPY_ID_SUFFIX
  })
  root.querySelectorAll<HTMLLabelElement>('label[for]').forEach(label => {
    if (!label.htmlFor.endsWith(COPY_ID_SUFFIX)) label.htmlFor += COPY_ID_SUFFIX
  })
}
let copyObserver: MutationObserver | null = null
const setCopyEl = (el: Element | ComponentPublicInstance | null) => {
  copyObserver?.disconnect()
  copyObserver = null
  if (!(el instanceof Element)) return
  suffixIds(el)
  copyObserver = new MutationObserver(() => suffixIds(el))
  copyObserver.observe(el, { childList: true, subtree: true, attributes: true, attributeFilter: ['id', 'for'] })
}
onBeforeUnmount(() => copyObserver?.disconnect())

const hotkeyTitle = computed(() => {
  const action = isToggleSetting(id.value) ? t('Set a hotkey to toggle this setting') : t('Set a hotkey to open this setting')
  return hotkey.value ? `${action} (${formatHotkey(normalizeHotkey(hotkey.value) ?? hotkey.value)})` : action
})

const save = (value: string) => {
  ctx.setHotkey(id.value, value)
  recordingIn.value = null
}
</script>

<style scoped>
.setting-row.setting-group {
  margin-bottom: 0;
  padding-bottom: 12px;
}

.setting-row.settings-actions {
  margin-top: 0;
  padding-top: 4px;
}

/* The first line shares a row with the buttons; everything after it spans the full width. */
.setting-row-line {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  align-items: start;
  column-gap: 4px;
}

.setting-row-main {
  display: contents;
}

.setting-row-main > :deep(*) {
  grid-column: 1 / -1;
  min-width: 0;
}

.setting-row-main > :deep(:first-child) {
  grid-column: 1;
  grid-row: 1;
}

.setting-row.settings-actions .setting-row-main {
  display: flex;
  gap: 8px;
  grid-column: 1;
  grid-row: 1;
}

.setting-row-actions {
  display: flex;
  grid-column: 2;
  grid-row: 1;
  gap: 2px;
  opacity: var(--setting-actions-opacity, 1);
}

.setting-row :deep(input[type="number"]::-webkit-inner-spin-button) {
  opacity: var(--setting-actions-opacity, 1);
}

@media (hover: hover) {
  .setting-row:not(:hover):not(:has(.setting-row-action:focus-visible)) {
    --setting-actions-opacity: 0;
  }
}

.setting-row-action {
  min-width: 22px;
  height: 22px;
  padding: 0 1px;
  border: none;
  background: transparent;
  color: var(--vscode-descriptionForeground);
  cursor: pointer;
  font-size: 16px;
  line-height: 1;
  border-radius: 3px;
}

.setting-row-action:hover {
  background: var(--vscode-toolbar-hoverBackground, var(--vscode-list-hoverBackground));
  color: var(--vscode-foreground);
}

.setting-row-action.hotkey.active {
  padding: 0 4px;
  font-size: 12px;
  font-family: monospace;
  border: 1px solid var(--vscode-widget-border);
}

.setting-row-action.star {
  font-size: 20px;
  padding-bottom: 2px;
}

.setting-row-action.star.active {
  color: var(--vscode-editorWarning-foreground, #cca700);
}
</style>
