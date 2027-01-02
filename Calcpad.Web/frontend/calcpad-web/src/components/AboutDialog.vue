<template>
  <dialog ref="dialog" class="modal-card about" aria-labelledby="about-title"
    @close="emit('close')" @keydown.stop>
    <header>
      <form method="dialog">
        <h2 id="about-title">{{ t('About') }}</h2>
        <button class="icon" :aria-label="t('Close')" :title="t('Close')" autofocus>
          <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
            <path d="M3 3l10 10M13 3L3 13" stroke="currentColor" stroke-width="1.5" />
          </svg>
        </button>
      </form>
      <div class="brand">
        <img :src="CALCPAD_ICON_URL" width="60" height="60" alt="" />
        <div>
          <div class="product">
            <strong>CalcpadCE</strong>
            <span class="badge">{{ t('Version') }} {{ version }}</span>
          </div>
          <div class="links">
            <a v-for="link in links" :key="link.url" :href="link.url" @click.prevent="openUrl(link.url)">
              {{ t(link.label) }}
              <svg width="13" height="13" viewBox="0 0 16 16" aria-hidden="true">
                <path d="M4 12l8-8M4 4h8v8" fill="none" stroke="currentColor" stroke-width="1.5" />
              </svg>
            </a>
          </div>
        </div>
      </div>
    </header>
    <nav>
      <button v-for="tab in tabs" :key="tab" :aria-pressed="page === tab" @click="page = tab">
        {{ t(tab) }}
        <span v-if="tab === 'Components'" class="badge">{{ components.length }}</span>
      </button>
    </nav>
    <div v-if="page === 'Components'" class="inventory" tabindex="0">
      <table>
        <thead>
          <tr><th>{{ t('Component') }}</th><th>{{ t('Version') }}</th><th>{{ t('License') }}</th></tr>
        </thead>
        <tbody>
          <tr v-for="item in components" :key="item.name + ':' + item.version + ':' + item.ecosystem">
            <td>{{ item.name }}</td><td>{{ item.version }}</td><td>{{ item.license }}</td>
          </tr>
        </tbody>
      </table>
    </div>
    <pre v-else :key="page" tabindex="0">{{ page === 'Third-party notices' ? notices : license }}</pre>
    <footer>
      <div v-for="credit in credits" :key="credit">{{ credit }}</div>
    </footer>
  </dialog>
</template>

<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { openUrl } from '@tauri-apps/plugin-opener'
import { useI18n } from 'vue-i18n'
import { CALCPAD_ICON_URL } from 'calcpad-frontend/vue/calcpad-icon'
import notices from '../../../../../THIRD-PARTY-NOTICES.txt?raw'
import license from '../../../../../LICENSE?raw'

const emit = defineEmits<{ close: [] }>()
const { t } = useI18n()
const version = import.meta.env.VITE_APP_VERSION
const links = [
  { label: 'Website', url: 'https://calcpad-ce.org/' },
  { label: 'GitHub', url: 'https://github.com/imartincei/CalcpadCE' },
]
const credits = license.split(/\r?\n/).filter(line => line.startsWith('Copyright')).map(line => line.replace('(c)', '©'))
const dialog = ref<HTMLDialogElement>()
const tabs = ['Components', 'Third-party notices', 'MIT License']
const page = ref(tabs[0])

const inventory = notices.split('## Components by licence')[1].split('## Licence texts')[0]
const components = inventory.split(/^### /m).slice(1).flatMap(section => {
  const [license, ...lines] = section.trim().split(/\r?\n/)
  return lines.filter(line => line.startsWith('| ') && !line.startsWith('| Component |')).map(line => {
    const [, name, version, ecosystem] = line.split('|').map(cell => cell.trim())
    return { name, version, ecosystem, license }
  })
}).sort((a, b) => a.name.replace(/^@/, '').localeCompare(b.name.replace(/^@/, '')))

onMounted(() => dialog.value!.showModal())
</script>

<style scoped>
.about[open] {
  --accent: var(--vscode-textLink-foreground);
  --line: color-mix(in srgb, currentColor 14%, transparent);
  --muted: color-mix(in srgb, currentColor 74%, var(--vscode-editor-background));
  display: flex;
  flex-direction: column;
  margin: auto;
  padding: 0;
  width: 680px;
  height: 600px;
  max-width: 94vw;
  max-height: 92vh;
  min-width: 0;
  background: var(--vscode-editor-background);
  color: var(--vscode-editor-foreground);
  border: 1px solid var(--line);
  border-radius: 14px;
  box-shadow: 0 20px 60px #0004;
  user-select: text;
}

.about::backdrop { background: rgb(10 20 34 / 42%); }
:focus-visible { outline: 2px solid var(--accent); outline-offset: -2px; }
header {
  padding: 12px 22px 18px;
  background: linear-gradient(120deg, color-mix(in srgb, var(--accent) 8%, transparent), transparent 80%);
}
form, .brand, .product, .links, nav, a { display: flex; align-items: center; }
form { justify-content: space-between; }
h2 { font-size: 14px; font-weight: 600; }
button.icon { width: 28px; height: 28px; border-radius: 6px; margin-right: -8px; }
.brand { gap: 14px; margin-top: 6px; }
.product { gap: 6px 12px; flex-wrap: wrap; }
strong { font-size: 26px; letter-spacing: -0.6px; line-height: 1.2; }
.badge {
  font-size: 12px;
  font-weight: 500;
  color: var(--accent);
  background: color-mix(in srgb, var(--accent) 10%, transparent);
  padding: 2px 8px;
  border-radius: 12px;
}
.links { gap: 6px 18px; margin-top: 6px; flex-wrap: wrap; }
a { gap: 3px; color: var(--accent); text-decoration: none; font-weight: 500; }
a:hover { text-decoration: underline; }

nav { padding: 0 22px; gap: 0 22px; flex-wrap: wrap; border-bottom: 1px solid var(--line); }
nav button {
  background: transparent;
  color: var(--muted);
  gap: 6px;
  padding: 0;
  height: 40px;
  font-weight: 600;
  border-radius: 0;
}
nav button:hover, nav button[aria-pressed="true"] { color: var(--accent); background: transparent; }
nav button[aria-pressed="true"] { box-shadow: inset 0 -2px var(--accent); }

.inventory, pre { flex: 1; overflow: auto; min-height: 80px; overflow-wrap: anywhere; }
pre { padding: 18px 22px; white-space: pre-wrap; line-height: 1.6; }
table { width: 100%; border-spacing: 0; table-layout: fixed; }
th, td { text-align: left; padding: 8px 10px; }
th { position: sticky; top: 0; background: var(--vscode-editorWidget-background); font-size: 12px; }
th:first-child { width: 48%; }
th:nth-child(2) { width: 20%; }
th:first-child, td:first-child { padding-left: 22px; }
td { border-bottom: 1px solid var(--line); }
td:not(:first-child) { color: var(--muted); font-variant-numeric: tabular-nums; }
tbody tr:hover { background: var(--vscode-list-hoverBackground); }
footer { border-top: 1px solid var(--line); padding: 12px 22px; font-size: 12px; color: var(--muted); line-height: 1.55; }

@media (max-width: 470px) {
  header, nav, footer { padding-inline: 14px; }
  nav { column-gap: 12px; font-size: 12px; }
  th:first-child, td:first-child { padding-left: 14px; }
  .brand { gap: 8px; }
  strong { font-size: 22px; }
}
</style>
