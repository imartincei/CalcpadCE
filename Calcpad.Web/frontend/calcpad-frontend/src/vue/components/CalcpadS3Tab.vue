<template>
  <div ref="root" class="s3-tab">
    <section>
      <h4 class="sub-title">{{ t('Account') }}</h4>
      <p class="note">{{ t('Server') }}: <span class="mono">{{ s3Url }}</span></p>
      <template v-if="session.connected && session.user">
        <p class="note">{{ t('Signed in as') }} <strong>{{ session.user.username }}</strong> ({{ t(session.user.role) }})</p>
        <div class="actions">
          <button class="secondary" :disabled="busy" @click="signOut">{{ t('Sign out') }}</button>
        </div>
      </template>
      <template v-else>
        <div class="field">
          <label for="s3Username">{{ t('Username') }}</label>
          <input id="s3Username" v-model="username" type="text" autocomplete="username" @keyup.enter="signIn" />
        </div>
        <div class="field">
          <label for="s3Password">{{ t('Password') }}</label>
          <input id="s3Password" v-model="password" type="password" autocomplete="current-password" @keyup.enter="signIn" />
        </div>
        <div class="actions">
          <button :disabled="busy || !username || !password" @click="signIn">{{ t('Sign in') }}</button>
        </div>
      </template>
      <p v-if="accountError" class="error">{{ accountError }}</p>
    </section>

    <template v-if="session.connected && session.user">
      <section>
        <h4 class="sub-title">{{ t('Buckets') }}</h4>
        <ul class="list">
          <li v-for="b in buckets" :key="b.name">
            <span>{{ b.name }}</span>
            <span class="badge">{{ t(b.kind) }}</span>
            <span class="muted">{{ t(b.access) }}</span>
          </li>
          <li v-if="!buckets.length" class="muted">{{ t('No buckets.') }}</li>
        </ul>
        <div v-if="isAdmin" class="field">
          <label for="s3NewBucket">{{ t('Create bucket') }}</label>
          <input id="s3NewBucket" v-model="newBucketName" type="text" :placeholder="t('Name')" @keyup.enter="createBucket" />
          <select v-model="newBucketKind">
            <option value="Library">{{ t('Library') }}</option>
            <option value="Project">{{ t('Project') }}</option>
          </select>
          <div class="actions">
            <button :disabled="busy || !newBucketName.trim()" @click="createBucket">{{ t('Create') }}</button>
          </div>
        </div>
        <p v-if="bucketError" class="error">{{ bucketError }}</p>
      </section>

      <section>
        <h4 class="sub-title">{{ t('Files') }}</h4>
        <div class="field">
          <label for="s3Bucket">{{ t('Bucket') }}</label>
          <select id="s3Bucket" v-model="selectedBucket" @change="loadObjects">
            <option value="">{{ t('(select)') }}</option>
            <option v-for="b in buckets" :key="b.name" :value="b.name">{{ b.name }}</option>
          </select>
        </div>
        <div v-if="selectedBucket" class="actions">
          <button class="secondary" :disabled="inputMode" :title="insertHint" @click="insert(`#LibraryPath {s3:${selectedBucket}}`)">#LibraryPath</button>
          <button class="secondary" :disabled="inputMode" :title="insertHint" @click="insert(`#ProjectPath {s3:${selectedBucket}}`)">#ProjectPath</button>
        </div>
        <div v-if="selectedBucket" class="field">
          <label for="s3Prefix">{{ t('Folder') }}</label>
          <input id="s3Prefix" v-model="prefix" type="text" placeholder="folder/" @keyup.enter="loadObjects" />
          <div class="actions">
            <button :disabled="busy" @click="loadObjects(); loadCheckouts()">{{ t('Refresh') }}</button>
          </div>
        </div>
        <div v-if="selectedBucket" class="field">
          <label for="s3Mode">{{ t('Reference by') }}</label>
          <select id="s3Mode" v-model="refMode">
            <option value="path">{{ t('Path') }}</option>
            <option value="latest">{{ t('ID (latest)') }}</option>
            <option value="pinned">{{ t('ID (pinned version)') }}</option>
          </select>
        </div>
        <ul v-if="selectedBucket" class="list">
          <li v-for="o in objects" :key="o.key" class="object">
            <div class="object-name" :title="o.key">{{ o.key }}</div>
            <div class="muted">
              v{{ o.version }} · {{ shortId(o.baseId) }} · {{ shortId(o.id) }}
              <span v-if="o.type === 'module'" class="badge" :title="t('Changes need a new version that is tested, vetted, and approved')">{{ t('module') }}</span>
            </div>
            <p v-if="o.altered" class="error">{{ t('Changed directly in storage. Worksheets that use this module get an error until an admin restores or deletes it.') }}</p>
            <div v-if="o.lockedBy" class="lock">{{ lockText(o.lockedBy, o.lockedAt) }}</div>
            <div class="actions">
              <template v-if="canReference(o)">
                <button class="secondary" :disabled="inputMode" :title="insertHint" @click="insert(includeText(o))">#include</button>
                <button class="secondary" :disabled="inputMode" :title="insertHint" @click="insert(readText(o))">#read</button>
              </template>
              <button v-if="localCopy(o.key)" class="secondary" :disabled="isPending(selectedBucket, o.key)" :title="t('Open your working copy')" @click="act('open', localCopy(o.key)!)">{{ t('Open') }}</button>
              <button v-if="canCheckOut(o)" class="secondary" :disabled="isPending(selectedBucket, o.key)" :title="t('Lock this file, and open an editable copy of it')" @click="act('checkout', { bucket: selectedBucket, key: o.key })">{{ t('Check out') }}</button>
              <button v-if="!o.altered" class="secondary" :disabled="isPending(selectedBucket, o.key)" :title="t('Save a copy of this version outside the S3 folders. It keeps its ID, so you can submit it as the next module version.')" @click="act('copy', { bucket: selectedBucket, key: o.key })">{{ t('Save a copy') }}</button>
              <button v-if="canRelease(o)" class="secondary" :disabled="isPending(selectedBucket, o.key)" @click="release(o)">{{ t('Release lock') }}</button>
            </div>
          </li>
          <li v-if="!objects.length" class="muted">{{ t('No files.') }}</li>
        </ul>
        <p v-if="filesError" class="error">{{ filesError }}</p>
      </section>

      <section v-if="submissions.length">
        <h4 class="sub-title">{{ t('Waiting for approval') }}</h4>
        <p class="note">{{ t('Module versions in this bucket. Only their own ID finds them until an admin approves them.') }}</p>
        <ul class="list">
          <li v-for="s in submissions" :key="s.info.id!" class="object">
            <div class="object-name" :title="s.info.key">{{ s.info.key }}</div>
            <div class="muted">v{{ s.info.version }} · {{ shortId(s.info.id) }} · {{ s.info.updatedBy }} · {{ s3Time(s.info.updatedAt) }}</div>
            <p v-if="s.info.altered" class="error">{{ t('Changed directly in storage, so it can\'t be approved.') }}</p>
            <div v-else-if="s.outdated" class="lock">{{ t('Another version was approved since. Submit it again, based on that one.') }}</div>
            <div v-for="stage in stages" :key="stage" class="muted">
              {{ stage === 'testing' ? t('Testing') : t('Vetting') }}: <span :class="{ lock: s[stage].status === 'changes_requested' }">{{ t(statusText[s[stage].status]) }}</span>
              <div v-for="r in s[stage].reviews" :key="r.by" class="review">{{ r.approved ? '✓' : '✗' }} {{ r.by }}, {{ s3Time(r.at) }}<template v-if="r.note">: {{ r.note }}</template></div>
            </div>
            <div class="field">
              <label :for="`s3Note-${s.info.id}`">{{ t('Note') }}</label>
              <textarea :id="`s3Note-${s.info.id}`" v-model="notes[s.info.id!]" rows="2" maxlength="4000" :placeholder="t('How you checked it, or what has to change')" />
            </div>
            <div class="actions">
              <button class="secondary" :disabled="inputMode" :title="insertHint" @click="insert(includeVersion(s.info))">#include</button>
              <button class="secondary" :disabled="isPending(selectedBucket, s.info.key)" @click="act('copy', { bucket: selectedBucket, key: s.info.key }, { versionId: s.info.id! })">{{ t('Save a copy') }}</button>
              <template v-for="stage in openStages(s)" :key="stage">
                <button class="secondary" :disabled="busy" @click="review(s, stage, true)">{{ stage === 'testing' ? t('Approve testing') : t('Approve vetting') }}</button>
                <button class="secondary" :disabled="busy || !notes[s.info.id!]?.trim()" :title="t('Say in the note what has to change')" @click="review(s, stage, false)">{{ stage === 'testing' ? t('Request changes (testing)') : t('Request changes (vetting)') }}</button>
                <button v-if="s[stage].reviews.some(r => isMine(r.by))" class="secondary" :disabled="busy" @click="submission(s, 'DELETE', stage)">{{ stage === 'testing' ? t('Remove my testing result') : t('Remove my vetting result') }}</button>
              </template>
              <button v-if="accessTo(selectedBucket) === 'Admin'" :disabled="busy || s.outdated || s.info.altered || stages.some(stage => s[stage].status !== 'approved')" :title="t('Make this the version that everyone gets')" @click="submission(s, 'POST', 'approve')">{{ t('Approve for everyone') }}</button>
              <button v-if="canReject(s)" class="secondary" :disabled="busy" @click="submission(s, 'POST', 'reject')">{{ t('Reject') }}</button>
            </div>
          </li>
        </ul>
      </section>
      <p v-if="submissionError" class="error">{{ submissionError }}</p>

      <section>
        <h4 class="sub-title">{{ t('Checked out on this computer') }}</h4>
        <ul class="list">
          <li v-for="c in workingCopies" :key="`${c.bucket}/${c.key}`" class="object">
            <div class="object-name" :title="c.path">{{ c.bucket }}/{{ c.key }}</div>
            <div class="muted">
              v{{ c.baseVersion }}<template v-if="c.missing"> · {{ t('File missing') }}</template><template v-else-if="c.changed"> · {{ t('Changed') }}</template>
            </div>
            <div :class="c.lockHeld === false ? 'lock' : 'muted'">{{ lockState(c) }}</div>
            <p v-if="c.error" class="error">{{ c.error }}</p>
            <div class="actions">
              <template v-if="!c.missing">
                <button class="secondary" :disabled="isPending(c.bucket, c.key)" @click="act('open', c)">{{ t('Open') }}</button>
                <button :disabled="isPending(c.bucket, c.key)" :title="t('Upload your changes as a new version, and keep the file checked out and open')" @click="act('sync', c)">{{ t('Sync') }}</button>
                <button :disabled="isPending(c.bucket, c.key)" :title="t('Upload your changes, release the lock, and close the file')" @click="act('checkin', c)">{{ t('Check in and close') }}</button>
              </template>
              <button v-else class="secondary" :disabled="isPending(c.bucket, c.key)" :title="t('Download the file again')" @click="act('checkout', c)">{{ t('Check out') }}</button>
              <button class="secondary" :disabled="isPending(c.bucket, c.key)" :title="t('Release the lock without uploading')" @click="act('cancel', c)">{{ t('Cancel check-out') }}</button>
            </div>
          </li>
          <li v-if="!workingCopies.length" class="muted">{{ t('No files.') }}</li>
        </ul>
        <p v-for="(c, i) in unreadable" :key="i" class="error">{{ c.error }}</p>
        <p v-if="checkoutsError" class="error">{{ checkoutsError }}</p>
      </section>

      <section v-if="outputs.length">
        <h4 class="sub-title">{{ t('Pending outputs') }}</h4>
        <p class="note">{{ t('Files written by #write and #append. Others see them after you upload them.') }}</p>
        <ul class="list">
          <li v-for="c in outputs" :key="`${c.bucket}/${c.key}`" class="object">
            <div class="object-name" :title="c.path">{{ c.bucket }}/{{ c.key }}</div>
            <div class="muted" :title="c.writtenBy ?? ''">{{ writtenText(c) }}</div>
            <div v-if="c.replaces !== null" class="muted">{{ c.replaces ? t('Replaces a server file') : t('New file') }}</div>
            <div v-if="c.missing" class="muted">{{ t('File missing') }}</div>
            <p v-if="c.error" class="error">{{ c.error }}</p>
            <div class="actions">
              <button v-if="!c.missing" class="secondary" :disabled="outputBusy(c)" @click="act('open', c)">{{ t('Open') }}</button>
              <button v-if="!c.missing" :disabled="outputBusy(c)" @click="act('upload', c)">{{ t('Upload') }}</button>
              <button class="secondary" :disabled="outputBusy(c)" @click="act('discardOutput', c)">{{ t('Discard') }}</button>
            </div>
          </li>
        </ul>
        <div class="actions">
          <button :disabled="anyRunning" @click="uploadAll">{{ t('Upload all') }}</button>
        </div>
      </section>

      <section>
        <h4 class="sub-title">{{ t('Upload active file') }}</h4>
        <p class="note">{{ t('Check out an existing file to change it. If the name is taken, you can replace the file here, and the old one is archived.') }}</p>
        <p v-if="stampError" class="error">{{ stampError }}</p>
        <p v-if="!hasDocument" class="note">{{ t('No document is open.') }}</p>
        <template v-else>
          <div class="field">
            <label for="s3UploadBucket">{{ t('Bucket') }}</label>
            <select id="s3UploadBucket" v-model="uploadBucket">
              <option value="">{{ t('(select)') }}</option>
              <option v-for="b in writableBuckets" :key="b.name" :value="b.name">{{ b.name }}</option>
            </select>
          </div>
          <div class="field">
            <label for="s3UploadKey">{{ t('Key') }}</label>
            <input id="s3UploadKey" v-model="uploadKey" type="text" @input="keyEdited = true" />
          </div>
          <label v-if="!isPersonal(uploadBucket)" class="check" :title="t('Others get it once it is tested, vetted, and approved. After that, it only changes by new versions.')">
            <input v-model="asModule" type="checkbox" /> {{ t('Submit as a module version for approval') }}
          </label>
          <div class="actions">
            <button :disabled="busy || !uploadBucket || !uploadKey.trim()" @click="upload()">{{ t('Upload') }}</button>
            <button v-if="inTheWay" class="secondary" :disabled="busy" @click="upload(inTheWay.id)">{{ asModule ? t('Submit as the version after v{version}', { version: inTheWay.version }) : t('Replace v{version}, and archive it', { version: inTheWay.version }) }}</button>
          </div>
          <p v-if="uploadError" class="error">{{ uploadError }}</p>
          <p v-if="uploadedInfo" class="note">
            {{ asModule ? t('Submitted for approval') : t('Uploaded') }}: v{{ uploadedInfo.version }} ({{ shortId(uploadedInfo.id) }})
          </p>
        </template>
      </section>
      <p v-if="actionMessage" class="status" :class="{ error: actionFailed }" role="status">{{ actionMessage }}</p>
    </template>
  </div>
</template>

<script lang="ts">
import { ref } from 'vue'
import type { S3Session } from '../../types/s3'

// Shared, so every pane shows the same account.
const session = ref<S3Session>({ connected: false, url: null, user: null })
const accountError = ref('')
</script>

<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed, onMounted, onUnmounted, reactive, watch } from 'vue'
import type { S3Bucket, S3BucketKind, S3Change, S3Checkout, S3Current, S3ObjectInfo, S3Result, S3Submission, S3UploadReply } from '../../types/s3'
import { CPDZ_KEY_REQUIRED, normalizeS3Url } from '../../services/s3'
import { createS3ChangeList } from '../../services/s3-changes'
import { s3ErrorText } from '../../services/s3-errors'
import { s3Time, type S3Action, type S3Target } from '../../services/s3-checkouts'

const { t, locale } = useI18n()

interface Props {
  s3Url: string
  /** The active document's path or URI, which names the default upload key. */
  docKey?: string
  hasDocument?: boolean
  inputMode?: boolean
}

const props = withDefaults(defineProps<Props>(), { docKey: '', hasDocument: false, inputMode: false })

const emit = defineEmits<{
  'insert-text': [text: string]
  'request': [message: Record<string, unknown>]
}>()

// Unique across tab instances, so another pane's or a late reply can't match.
const requestPrefix = `s3-${Math.random().toString(36).slice(2)}`
let requestSeq = 0
const nextId = () => `${requestPrefix}-${++requestSeq}`
const pending = new Map<string, { resolve: (reply: S3Result) => void; quiet: boolean }>()
const inFlight = ref(0)
const busy = computed(() => inFlight.value > 0)

const onMessage = (event: MessageEvent) => {
  const message = event.data
  if (message?.type === 's3Waiting') {
    const action = pendingActions.get(message.id)
    if (action) action.waiting = !!message.waiting
    return
  }
  if (message?.type !== 's3Response') return
  const waiting = pending.get(message.id)
  if (!waiting) return
  pending.delete(message.id)
  if (!waiting.quiet) inFlight.value--
  waiting.resolve({ status: message.status, data: message.data })
}

/** A quiet request doesn't show as busy. */
function post(message: Record<string, unknown>, quiet = false, id = nextId()): Promise<S3Result> {
  if (!quiet) inFlight.value++
  return new Promise(resolve => {
    pending.set(id, { resolve, quiet })
    emit('request', { ...message, id })
  })
}

const request = (method: string, path: string, body?: unknown) =>
  post({ type: 's3Request', method, path, body })

const endSession = () => request('DELETE', 'session')

// Bumped whenever the session is reset, so older replies are dropped.
let epoch = 0

/** The reply, or null when the session changed or expired meanwhile. */
async function send(message: Record<string, unknown>, quiet = false): Promise<S3Result | null> {
  const started = epoch
  const reply = await post(message, quiet)
  if (started !== epoch) return null
  if (reply.status !== 401) return reply
  resetSession()
  accountError.value = t('Your session has expired. Sign in again.')
  return null
}

const call = (method: string, path: string, body?: unknown) => send({ type: 's3Request', method, path, body })

const errorOf = (reply: S3Result): string => {
  const error = (reply.data as { error?: unknown } | null)?.error
  if (error === CPDZ_KEY_REQUIRED) return t(CPDZ_KEY_REQUIRED)
  return error ? s3ErrorText(t, String(error)) : `${t('Request failed')} (${reply.status})`
}

const username = ref('')
const password = ref('')
const buckets = ref<S3Bucket[]>([])
const bucketError = ref('')
const newBucketName = ref('')
const newBucketKind = ref<S3BucketKind>('Library')
const selectedBucket = ref('')
const prefix = ref('')
const objects = ref<S3Change[]>([])
const filesError = ref('')
const refMode = ref<'path' | 'latest' | 'pinned'>('path')
const uploadBucket = ref('')
const uploadKey = ref('')
const keyEdited = ref(false)
const uploadError = ref('')
const stampError = ref('')
const uploadedInfo = ref<S3ObjectInfo | null>(null)
const asModule = ref(false)
/** The version whose name the last upload wanted. */
const inTheWay = ref<S3Current | null>(null)
const stages = ['testing', 'vetting'] as const
const statusText = { pending: 'Pending review', approved: 'Approved', changes_requested: 'Changes requested' }
const submissions = ref<S3Submission[]>([])
const submissionError = ref('')
const notes = reactive<Record<string, string>>({})
const checkouts = ref<S3Checkout[]>([])
const checkoutsError = ref('')
const actionMessage = ref('')
const actionFailed = ref(false)
/** The actions running, by request; one waiting for an answer leaves its file free. */
const pendingActions = reactive(new Map<string, { target: string; waiting: boolean }>())

const isAdmin = computed(() => session.value.user?.role === 'Admin')
const writableBuckets = computed(() => buckets.value.filter(b => b.access !== 'Viewer'))
const isPersonal = (bucket: string) => buckets.value.find(b => b.name === bucket)?.kind === 'User'
const insertHint = computed(() => props.inputMode ? t('Unavailable in input mode') : '')

const shortId = (id: string | null) => (id ?? '').slice(0, 8)

function defaultKey(): string {
  let decoded = props.docKey
  try {
    decoded = decodeURIComponent(props.docKey)
  } catch {
    // keep the raw key
  }
  const base = decoded.split(/[\\/]/).pop() ?? ''
  if (!/\.[^.]+$/.test(base)) return ''
  const folder = prefix.value.replace(/^\/+/, '')
  return folder && !folder.endsWith('/') ? `${folder}/${base}` : `${folder}${base}`
}

function refreshDefaultKey() {
  if (!keyEdited.value) uploadKey.value = defaultKey()
}

watch(() => props.docKey, () => {
  keyEdited.value = false
  refreshDefaultKey()
})
watch(prefix, refreshDefaultKey)

// Upload results only apply to the file and target they came from.
let uploadContext = 0
function resetUpload() {
  uploadContext++
  uploadError.value = ''
  uploadedInfo.value = null
  inTheWay.value = null
}
watch(uploadBucket, bucket => {
  if (isPersonal(bucket)) asModule.value = false
})
watch([() => props.docKey, uploadBucket, uploadKey, asModule], resetUpload, { flush: 'sync' })

function applySession(data: S3Session | null) {
  session.value = data ?? { connected: false, url: null, user: null }
}

function clearAccountData() {
  epoch++
  listing++
  shown = null
  buckets.value = []
  objects.value = []
  submissions.value = []
  submissionError.value = ''
  selectedBucket.value = ''
  uploadBucket.value = ''
  bucketError.value = ''
  filesError.value = ''
  stampError.value = ''
  checkouts.value = []
  checkoutsError.value = ''
  actionMessage.value = ''
  resetUpload()
}

function resetSession() {
  clearAccountData()
  applySession(null)
}

// Also fires for a sign-in or sign-out in another pane.
watch(() => session.value.connected ? session.value.user?.id : null, id => {
  clearAccountData()
  if (id) {
    void loadBuckets()
    void loadCheckouts()
  }
}, { flush: 'sync' })

async function loadSession() {
  const reply = await call('GET', 'session')
  if (!reply) return
  const data = reply.status === 200 ? reply.data as S3Session : null
  if (data?.connected && normalizeS3Url(data.url ?? '') !== normalizeS3Url(props.s3Url)) {
    void endSession()
    return
  }
  const before = epoch
  applySession(data)
  // An unchanged account doesn't reach the watcher.
  if (before === epoch && session.value.connected) await Promise.all([loadBuckets(), loadCheckouts()])
}

watch(() => props.s3Url, () => {
  resetSession()
  accountError.value = ''
  void loadSession()
})

async function signIn() {
  if (!username.value || !password.value) return
  accountError.value = ''
  const started = epoch
  const reply = await request('POST', 'session', { url: props.s3Url, username: username.value, password: password.value })
  // A sign-in from another pane is not a reason to end the session.
  if (started !== epoch && !session.value.connected) {
    if (reply.status === 200) void endSession()
    return
  }
  if (reply.status !== 200) {
    accountError.value = errorOf(reply)
    return
  }
  password.value = ''
  applySession(reply.data as S3Session)
}

async function signOut() {
  resetSession()
  accountError.value = ''
  await endSession()
}

async function loadBuckets() {
  bucketError.value = ''
  const reply = await call('GET', 'remote/buckets')
  if (!reply) return
  if (reply.status !== 200) {
    bucketError.value = errorOf(reply)
    return
  }
  buckets.value = Array.isArray(reply.data) ? reply.data : []
}

async function createBucket() {
  const name = newBucketName.value.trim()
  if (!name) return
  bucketError.value = ''
  const reply = await call('POST', 'remote/buckets', { name, kind: newBucketKind.value })
  if (!reply) return
  if (reply.status < 200 || reply.status >= 300) {
    bucketError.value = errorOf(reply)
    return
  }
  newBucketName.value = ''
  await loadBuckets()
}

const REFRESH_MS = 30_000
const root = ref<HTMLElement>()
let listing = 0
// The list on screen, and how to fetch it again.
let shown: { refresh: (quiet: boolean) => Promise<void> } | null = null

function follow(bucket: string, folder: string) {
  const current = ++listing
  let quietly = false
  const newChangeList = () => createS3ChangeList(ifNoneMatch => send({
    type: 's3Request',
    method: 'GET',
    path: `remote/buckets/${encodeURIComponent(bucket)}/changes`,
    body: ifNoneMatch && { ifNoneMatch },
  }, quietly))
  let changes = newChangeList()
  const trimmed = folder.replace(/\\/g, '/').replace(/^\/+|\/+$/g, '')
  const start = trimmed && `${trimmed}/`
  return {
    async refresh(quiet: boolean) {
      quietly = quiet
      const result = await changes.refresh()
      if (!result || current !== listing) return
      const { status } = result.reply
      const waiting = status === 200 || status === 304
        ? await send({ type: 's3Request', method: 'GET', path: `remote/buckets/${encodeURIComponent(bucket)}/submissions` }, quiet) : null
      if (current !== listing) return
      submissions.value = waiting?.status === 200
        ? (waiting.data as S3Submission[]).filter(s => s.info.key.startsWith(start)) : []
      if (status !== 200 && status !== 304) {
        // Access was removed or the bucket deleted.
        const gone = status === 403 || status === 404
        if (gone) {
          objects.value = []
          // So the files are listed again if access returns.
          changes = newChangeList()
        }
        if (gone || !quiet) filesError.value = errorOf(result.reply)
        return
      }
      if (!result.changed) return
      filesError.value = ''
      objects.value = result.objects.filter(o => o.latest && o.key.startsWith(start))
    },
  }
}

async function loadObjects() {
  filesError.value = ''
  objects.value = []
  submissions.value = []
  submissionError.value = ''
  shown = selectedBucket.value ? follow(selectedBucket.value, prefix.value) : null
  await shown?.refresh(false)
}

function refreshInBackground() {
  if (document.hidden || !root.value?.getClientRects().length || !session.value.connected) return
  void loadCheckouts(true)
  void shown?.refresh(true)
}

async function loadCheckouts(quiet = false) {
  const reply = await send({ type: 's3Request', method: 'GET', path: 'checkouts' }, quiet)
  if (!reply) return
  if (reply.status !== 200) {
    if (!quiet) checkoutsError.value = errorOf(reply)
    return
  }
  checkoutsError.value = ''
  checkouts.value = (reply.data as { checkouts?: S3Checkout[] } | null)?.checkouts ?? []
}

type LocalFile = S3Checkout & { bucket: string; key: string; path: string }
const readable = computed(() => checkouts.value.filter((c): c is LocalFile => !!c.kind && !!c.bucket && !!c.key))
const workingCopies = computed(() => readable.value.filter(c => c.kind === 'checkout'))
const outputs = computed(() => readable.value.filter(c => c.kind === 'output'))
const unreadable = computed(() => checkouts.value.filter(c => !readable.value.includes(c as LocalFile) && c.error))

const writtenText = (c: S3Checkout) => c.writtenBy
  ? t('Written by {name} at {time}', { name: fileName(c.writtenBy), time: s3Time(c.writtenAt) })
  : t('Written by an unsaved worksheet at {time}', { time: s3Time(c.writtenAt) })

const localCopy = (key: string) =>
  workingCopies.value.find(c => c.bucket === selectedBucket.value && c.key === key && !c.missing)

const isMine = (user: string) => user === session.value.user?.username
const accessTo = (bucket: string) => buckets.value.find(b => b.name === bucket)?.access

const canCheckOut = (o: S3Change) =>
  o.type !== 'module' && accessTo(selectedBucket.value) !== 'Viewer' && (!o.lockedBy || isMine(o.lockedBy))
  && (!localCopy(o.key) || localCopy(o.key)!.lockHeld === false)

// Admins release anyone's lock; a user, their own that has no copy here.
const canRelease = (o: S3Change) => !!o.lockedBy
  && (isMine(o.lockedBy) ? !localCopy(o.key) : accessTo(selectedBucket.value) === 'Admin')

const lockText = (user: string, since?: string | null) => isMine(user)
  ? t('Checked out by you since {time}', { time: s3Time(since) })
  : t('Checked out by {user} since {time}', { user, time: s3Time(since) })

function lockState(c: LocalFile): string {
  if (c.lockHeld === null) return t('The server can\'t be reached')
  if (c.lockHeld) return t('Checked out by you')
  return c.lockedBy
    ? t('Lock lost: now checked out by {user} since {time}', { user: c.lockedBy, time: s3Time(c.lockedAt) })
    : t('Lock released')
}

const fileName = (path?: string | null) => (path ?? '').split(/[\\/]/).pop() ?? ''

const anyRunning = computed(() => [...pendingActions.values()].some(a => !a.waiting))
const isRunning = (target: string) => [...pendingActions.values()].some(a => a.target === target && !a.waiting)
const isPending = (bucket: string, key: string) => isRunning(`${bucket}/${key}`)
const outputBusy = (c: LocalFile) => isPending(c.bucket, c.key) || isRunning('*')

/** Runs in the host, which owns the editors and the dialogs. */
async function act(action: S3Action['action'], target: S3Target, extra: Partial<S3Action> = {}) {
  const id = nextId()
  const name = action === 'uploadAll' ? '*' : `${target.bucket}/${target.key}`
  pendingActions.set(id, { target: name, waiting: false })
  actionMessage.value = ''
  const started = epoch
  const { bucket, key, path } = target
  const reply = await post(
    { type: 's3Action', action, bucket, key, path, locale: locale.value, ...extra }, true, id)
  const superseded = pendingActions.get(id)?.waiting
  pendingActions.delete(id)
  // A later action on the file took over while this one waited for an answer
  if (started !== epoch || superseded) return
  if (reply.status === 401) {
    resetSession()
    accountError.value = t('Your session has expired. Sign in again.')
    return
  }
  const data = reply.data as { message?: string; error?: unknown } | null
  actionMessage.value = data?.message ?? (reply.status === 200 ? '' : errorOf(reply))
  actionFailed.value = !!data?.error
  await Promise.all([loadCheckouts(true), shown?.refresh(true)])
}

const canReject = (s: S3Submission) => accessTo(selectedBucket.value) === 'Admin'
  || accessTo(selectedBucket.value) === 'Contributor' && isMine(s.info.updatedBy ?? '')

/** The stages this user can give a result for now. */
const openStages = (s: S3Submission) => stages.filter(stage => stage === 'testing'
  || session.value.user?.isQa && !isMine(s.info.updatedBy ?? '') && s.testing.status === 'approved')

async function submission(s: S3Submission, method: string, action: string, body?: unknown) {
  submissionError.value = ''
  const reply = await call(method, `remote/buckets/${encodeURIComponent(selectedBucket.value)}/submissions/${s.info.id}/${action}`, body)
  if (!reply) return
  const failed = reply.status < 200 || reply.status >= 300
  await shown?.refresh(true)
  if (failed) submissionError.value = `${s.info.key}: ${errorOf(reply)}`
  else delete notes[s.info.id!]
}

const review = (s: S3Submission, stage: 'testing' | 'vetting', approved: boolean) =>
  submission(s, 'PUT', stage, { approved, note: notes[s.info.id!] ?? null })

const release = (o: S3Change) => act('release', { bucket: selectedBucket.value, key: o.key },
  { lockedBy: isMine(o.lockedBy!) ? undefined : o.lockedBy! })

const uploadAll = () => act('uploadAll', { bucket: '', key: '' },
  { outputs: outputs.value.map(({ bucket, key, path }) => ({ bucket, key, path })) })

const folderOf = (key: string) => key.slice(0, key.lastIndexOf('/') + 1)

const refId = (o: S3Change) => refMode.value === 'latest' ? o.baseId : o.id
const canReference = (o: S3Change) => refMode.value === 'path' || !!refId(o)

function reference(o: S3Change): string {
  const root = `{s3:${selectedBucket.value}}/`
  if (refMode.value === 'path') return root + o.key
  return root + folderOf(o.key) + refId(o)
}

const includeVersion = (info: S3ObjectInfo) => `#include {s3:${selectedBucket.value}}/${folderOf(info.key)}${info.id}`
const includeText = (o: S3Change) => `#include ${reference(o)}`
const readText = (o: S3Change) => `#read M from ${reference(o)}`

const insert = (text: string) => emit('insert-text', text + '\n')

function uploadRefusal(reply: S3Result, key: string): string {
  const data = reply.data as { code?: string; lockedBy?: string; lockedAt?: string } | null
  if (data?.code !== 'exists' && reply.status !== 423) return errorOf(reply)
  return data?.lockedBy && !isMine(data.lockedBy)
    ? t('{key} already exists, and is checked out by {user} since {time}.', { key, user: data.lockedBy, time: s3Time(data.lockedAt) })
    : t('{key} already exists. Replace it, or check it out to change it.', { key })
}

async function upload(replace?: string) {
  uploadError.value = ''
  uploadedInfo.value = null
  inTheWay.value = null
  stampError.value = ''
  const context = uploadContext
  const bucket = uploadBucket.value
  const key = uploadKey.value.trim()
  const reply = await send({ type: 's3Upload', bucket, key, replace, module: asModule.value || undefined })
  if (!reply) return
  const data = reply.status === 200 ? reply.data as S3UploadReply : null
  // Shown even after switching away, since the file is now behind the server.
  if (data && !data.stamped) {
    stampError.value = t('Uploaded {key}, but its new ID and version could not be written to the file.', { key })
  }
  if (context === uploadContext) {
    if (data) uploadedInfo.value = data.info
    else {
      uploadError.value = uploadRefusal(reply, key)
      inTheWay.value = (reply.data as { current?: S3Current | null } | null)?.current ?? null
    }
  }
  if (data && bucket === selectedBucket.value) await loadObjects()
}

let refreshTimer: ReturnType<typeof setInterval> | undefined

onMounted(() => {
  refreshTimer = setInterval(refreshInBackground, REFRESH_MS)
  window.addEventListener('message', onMessage)
  refreshDefaultKey()
  void loadSession()
})

onUnmounted(() => {
  clearInterval(refreshTimer)
  window.removeEventListener('message', onMessage)
})
</script>

<style scoped>
.s3-tab section {
  margin-bottom: 16px;
}

.sub-title {
  margin: 12px 0 8px 0;
  font-weight: 600;
}

.note,
.muted {
  color: var(--vscode-descriptionForeground);
}

.note {
  margin: 0 0 8px 0;
  line-height: 1.5;
}

.error {
  margin: 8px 0 0 0;
  color: var(--vscode-errorForeground, #f48771);
}

.mono {
  font-family: var(--vscode-editor-font-family, monospace);
  overflow-wrap: anywhere;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  margin-bottom: 10px;
}

.field input,
.field select {
  background: var(--vscode-input-background);
  color: var(--vscode-input-foreground);
  border: 1px solid var(--vscode-input-border, transparent);
  padding: 4px 6px;
  font-family: var(--vscode-font-family);
  border-radius: 2px;
}

.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin: 8px 0;
}

.review {
  margin-left: 12px;
  overflow-wrap: anywhere;
}

.field textarea {
  background: var(--vscode-input-background);
  color: var(--vscode-input-foreground);
  border: 1px solid var(--vscode-input-border, transparent);
  padding: 4px 6px;
  font-family: var(--vscode-font-family);
  resize: vertical;
}

.check {
  display: flex;
  align-items: center;
  gap: 6px;
}

.list {
  list-style: none;
  margin: 0 0 8px 0;
  padding: 0;
}

.list li {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  padding: 4px 0;
}

.list li.object {
  display: block;
  border-bottom: 1px solid var(--vscode-widget-border, transparent);
}

.object-name {
  overflow-wrap: anywhere;
}

.lock {
  color: var(--vscode-editorWarning-foreground, #cca700);
}

.status {
  position: sticky;
  bottom: 0;
  margin: 0;
  padding: 6px 0;
  white-space: pre-line;
  overflow-wrap: anywhere;
  background: var(--vscode-sideBar-background, var(--vscode-editor-background));
}

.badge {
  font-size: 0.85em;
  padding: 0 6px;
  border-radius: 8px;
  background: var(--vscode-badge-background);
  color: var(--vscode-badge-foreground);
}
</style>
