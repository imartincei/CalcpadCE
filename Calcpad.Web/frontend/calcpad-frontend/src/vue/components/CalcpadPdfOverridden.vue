<template>
  <p v-if="line !== null && line !== undefined" class="setting-warning">
    {{ t('Overridden by a later comment.') }}
    <button class="link-button" @click="emit('go-to-line', line + 1)">{{ t('Line {n}', { n: line + 1 }) }}</button>
  </p>
</template>

<script setup lang="ts">
import { useI18n } from 'vue-i18n'

const { t } = useI18n()

defineProps<{ line?: number | null }>()
const emit = defineEmits<{ 'go-to-line': [line: number] }>()
</script>

<style scoped src="../styles/pdf-section.css"></style>
