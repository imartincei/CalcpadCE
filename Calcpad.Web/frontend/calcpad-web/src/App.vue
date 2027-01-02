<template>
  <DesktopTitleBar v-if="isDesktop" :title="windowTitle" :can-save="activeDocumentCanSave" @command="onCommandRequest?.($event)" />
  <div class="app-layout" :class="{ resizing: isAnyDividerDragging }">
    <!-- v-show, not v-if: main.ts mounts a Vue app into #vue-sidebar. -->
    <div
      v-show="sidebarVisible"
      class="sidebar-pane"
      :style="{ width: sidebarWidth + 'px' }"
    >
      <div id="vue-sidebar"></div>
    </div>
    <!-- Drag to resize when open; click to toggle. -->
    <div
      class="resize-handle"
      :class="{ collapsed: !sidebarVisible, dragging: isResizing }"
      @mousedown="onSidebarHandleMouseDown"
      @dblclick="toggleSidebar"
      :title="sidebarVisible ? 'Drag to resize · double-click to collapse (Ctrl+Shift+B)' : 'Click to expand sidebar (Ctrl+Shift+B)'"
      role="separator"
      :aria-orientation="'vertical'"
      :aria-expanded="sidebarVisible"
    ></div>
    <!-- Document tabs span both the editor and the results. -->
    <div class="work-area" :class="{ 'ui-mode': uiModeFullscreen }">
      <div class="document-tabs">
        <template v-for="(group, gi) in groups" :key="group.id">
          <DocumentTabStrip
            v-if="uiModeFullscreen ? group.id === activeGroupId : gi === 0"
            :group-id="group.id"
            :tabs="group.tabs"
            :tab-count="tabCount"
            :active="group.id === activeGroupId && isSplit"
            @focus="onGroupFocus"
            @activate="onTabClick"
            @close="onTabClose"
            @new="onNewTab"
            @contextmenu="onTabContextMenu"
            @wheel="onTabListWheel"
          />
        </template>
        <div v-if="previewVisible" class="results-toolbar" role="toolbar" aria-label="Results controls" @contextmenu.prevent @wheel="onTabListWheel">
          <div class="preview-mode-group" role="group" aria-label="Result mode">
            <button
              v-if="resultModeAvailable('preview')"
              class="toolbar-btn"
              :class="{ active: resultMode === 'preview' }"
              :aria-pressed="resultMode === 'preview'"
              @click="setResultMode('preview')"
              :title="t('The document as written — #pre and #post both shown, entered #UI values ignored')"
            >{{ t('Preview') }}</button>
            <button
              v-if="resultModeAvailable('unwrapped')"
              class="toolbar-btn"
              :class="{ active: resultMode === 'unwrapped' }"
              :aria-pressed="resultMode === 'unwrapped'"
              @click="setResultMode('unwrapped')"
              :title="t('The source listing, with macros and includes resolved')"
            >{{ t('Unwrapped') }}</button>
            <button
              class="toolbar-btn"
              :class="{ active: resultMode === 'ui' }"
              :aria-pressed="resultMode === 'ui'"
              @click="setResultMode('ui')"
              :title="t('#UI input form — #post content is hidden')"
            >{{ t('Input') }}</button>
            <button
              v-if="resultModeAvailable('report')"
              class="toolbar-btn"
              :class="{ active: resultMode === 'report' }"
              :aria-pressed="resultMode === 'report'"
              @click="setResultMode('report')"
              :title="t('The print layout — #pre hidden, entered #UI values applied')"
            >{{ t('Report') }}</button>
          </div>
          <span v-if="resultMode === 'ui' && hasPauseSteps(uiPause)" class="preview-mode-group">
            <button
              class="toolbar-btn"
              :disabled="uiPause?.previous == null"
              @click="onUiPauseStep('previous')"
              :title="t('Back to the previous #pause')"
            >◀ {{ t('Previous') }}</button>
            <button
              class="toolbar-btn"
              :disabled="uiPause?.next == null"
              @click="onUiPauseStep('next')"
              :title="t('Continue past the next #pause')"
            >{{ t('Next') }} ▶</button>
          </span>
          <button
            v-if="resultMode === 'ui' && uiOverridesDirty"
            class="toolbar-btn"
            @click="onSaveUiOverrides"
            :title="t('Write the entered values into the document so they survive a reload')"
          >{{ t('Save values') }}</button>
        </div>
        <div class="tab-actions" role="toolbar" aria-label="Editor actions">
          <button
            class="icon"
            @click="onRunPreview"
            :title="autoRunEnabled ? t('Refresh preview (Ctrl+Alt+X)') : t('Run preview (Ctrl+Alt+X)')"
            :aria-label="autoRunEnabled ? t('Refresh preview') : t('Run preview')"
          >
            <RefreshIcon v-if="autoRunEnabled" />
            <svg v-else viewBox="0 0 16 16" aria-hidden="true"><path d="M4 2.5v11l9-5.5z" fill="currentColor"/></svg>
          </button>
          <button
            v-if="!uiModeFullscreen"
            class="icon"
            :class="{ active: isSplit }"
            @click="onToggleSplit"
            :title="isSplit ? 'Merge editor groups' : 'Split editor down (Ctrl+\\)'"
            :aria-label="isSplit ? t('Merge editor groups') : t('Split editor down')"
            :aria-pressed="isSplit"
          >
            <svg viewBox="0 0 16 16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.2"><rect x="2.5" y="2.5" width="11" height="11" rx="1"/><line x1="2.5" y1="8" x2="13.5" y2="8"/></svg>
          </button>
          <button
            class="icon results-sidebar-toggle"
            @click="uiModeFullscreen ? toggleUiPrint() : togglePreview()"
            :title="uiModeFullscreen ? (uiPrintVisible ? t('Hide the report') : t('Show the report')) : (previewVisible ? t('Hide the results pane (Ctrl+P)') : t('Show the results pane (Ctrl+P)'))"
            :aria-label="uiModeFullscreen ? (uiPrintVisible ? t('Hide the report') : t('Show the report')) : (previewVisible ? t('Hide the results pane') : t('Show the results pane'))"
          >
            <SidebarIcon side="right" :collapsed="uiModeFullscreen ? !uiPrintVisible : !previewVisible" />
          </button>
        </div>
      </div>
      <div
        class="document-panes"
        :class="{ 'split-layout': isSplit && !uiModeFullscreen }"
        :style="isSplit && !uiModeFullscreen ? {
          '--top-group-size': editorSplitRatio + 'fr',
          '--bottom-group-size': (1 - editorSplitRatio) + 'fr',
          '--results-width': previewVisible ? previewWidthRatio * 100 + '%' : '0px',
          '--pane-divider-width': previewVisible ? '4px' : '0px',
        } : undefined"
      >
    <div class="editor-pane">
      <div v-if="draggedFileNames.length && !uiModeFullscreen" class="file-drop-overlay" role="status" aria-live="polite">
        <svg viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round">
          <path d="M14 3H6a1 1 0 0 0-1 1v16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V8zM14 3v5h5M12 11v7m-3-3 3 3 3-3"/>
        </svg>
        <span class="file-drop-names">{{ draggedFileNames.join(', ') }}</span>
      </div>
      <!-- Editor groups, stacked; two when split. -->
      <div class="editor-groups">
        <template v-for="(group, gi) in groups" :key="group.id">
          <div
            v-show="!uiModeFullscreen || group.id === activeGroupId"
            class="editor-group"
            :class="{ 'active-group': group.id === activeGroupId && isSplit && !uiModeFullscreen }"
            :style="editorGroupStyle(gi)"
            @mousedown="onGroupFocus(group.id)"
          >
            <DocumentTabStrip
              v-if="gi > 0 && !uiModeFullscreen"
              :group-id="group.id"
              :tabs="group.tabs"
              :tab-count="tabCount"
              :active="group.id === activeGroupId && isSplit"
              @focus="onGroupFocus"
              @activate="onTabClick"
              @close="onTabClose"
              @new="onNewTab"
              @contextmenu="onTabContextMenu"
              @wheel="onTabListWheel"
            />
            <!-- Anchors the reveal button to the code area, not the tab strip. -->
            <div v-show="!uiModeFullscreen" class="editor-area" :data-editor-group="group.id" @wheel.ctrl.capture="onEditorWheel">
              <div class="editor-container" :ref="el => setEditorRef(group.id, el)"></div>
              <button
                v-if="!sidebarVisible && gi === 0"
                class="editor-sidebar-reveal"
                @click="toggleSidebar"
                :title="t('Show the sidebar (Ctrl+Shift+B)')"
                :aria-label="t('Show the sidebar')"
              >
                <SidebarIcon collapsed />
              </button>
            </div>
          </div>
          <!-- Horizontal divider between the two stacked groups. -->
          <div
            v-if="gi === 0 && isSplit && !uiModeFullscreen"
            class="group-divider"
            :class="{ dragging: draggingEditorDivider }"
            @mousedown="onEditorDividerMouseDown"
            role="separator"
            aria-orientation="horizontal"
          ></div>
        </template>
      </div>

      <!-- Outside .tab-strip so it isn't clipped. @mousedown.stop keeps the
           document-level closer from beating the click handler. -->
      <div
        v-if="tabContextMenu"
        class="tab-context-menu"
        :style="{ left: tabContextMenu.x + 'px', top: tabContextMenu.y + 'px' }"
        @mousedown.stop
        @click.stop
      >
        <button class="context-menu" @click="onContextClose">{{ t('Close') }}</button>
        <button
          class="context-menu"
          @click="onContextCloseOthers"
        >{{ t('Close Others') }}</button>
        <button class="context-menu" @click="onContextCloseAll">{{ t('Close All') }}</button>
        <template v-if="tabContextMenu.filePath">
          <div class="tab-context-sep" role="separator"></div>
          <button class="context-menu" @click="onContextOpenContainingFolder">
            Open Containing Folder
          </button>
          <button class="context-menu" @click="onContextCopyFullPath">
            Copy Full Path
          </button>
          <button class="context-menu" @click="onContextCopyRelativePath">
            Copy Relative Path
          </button>
        </template>
      </div>

      <!-- Problems context menu; replaces the broken default WebView menu. -->
      <div
        v-if="problemsContextMenu"
        class="tab-context-menu"
        :style="{ left: problemsContextMenu.x + 'px', top: problemsContextMenu.y + 'px' }"
        @mousedown.stop
        @click.stop
      >
        <button
          v-if="problemsContextMenu.problem"
          class="context-menu"
          @click="onCopyProblem"
        >{{ t('Copy') }}</button>
        <button
          class="context-menu"
          :disabled="problems.length === 0"
          @click="onCopyAllProblems"
        >{{ t('Copy All') }}</button>
      </div>

      <!-- Output context menu — same copy mechanism as the Problems panel. -->
      <div
        v-if="outputContextMenu"
        class="tab-context-menu"
        :style="{ left: outputContextMenu.x + 'px', top: outputContextMenu.y + 'px' }"
        @mousedown.stop
        @click.stop
      >
        <button
          v-if="outputContextMenu.line"
          class="context-menu"
          @click="onCopyOutputLine"
        >Copy</button>
        <button
          class="context-menu"
          :disabled="filteredOutputLines.length === 0"
          @click="onCopyAllOutput"
        >Copy All</button>
      </div>

      <!-- Bottom panel (Problems / Output) — reflects the ACTIVE group. -->
      <div v-if="bottomPanelOpen && !uiModeFullscreen" class="bottom-panel">
        <div class="bottom-panel-header">
          <button
            class="panel-tab"
            :class="{ active: activeBottomTab === 'problems' }"
            @click="activeBottomTab = 'problems'"
          >
            Problems
            <span v-if="errorCount + warningCount + infoCount > 0" class="problems-badge" :class="errorCount > 0 ? 'error' : warningCount > 0 ? 'warning' : 'info'">
              {{ errorCount + warningCount + infoCount }}
            </span>
          </button>
          <button
            class="panel-tab"
            :class="{ active: activeBottomTab === 'output' }"
            @click="activeBottomTab = 'output'"
          >
            Output
          </button>
          <select
            v-if="activeBottomTab === 'output'"
            class="output-channel-select"
            v-model="activeOutputChannel"
            title="Output channel"
          >
            <option v-for="ch in (['app', 'preview', 'server', 'html'] as OutputChannel[])" :key="ch" :value="ch">
              {{ OUTPUT_CHANNEL_LABELS[ch] }}
            </option>
          </select>
          <span v-if="isSplit" class="panel-scope" :title="'Showing the active editor group'">
            {{ activeGroupLabel }}
          </span>
          <span class="spacer"></span>
          <button v-if="activeBottomTab === 'output'" class="toolbar-btn" @click="clearOutput" title="Clear Output">⌫</button>
          <button class="toolbar-btn" @click="bottomPanelOpen = false">✕</button>
        </div>
        <!-- Problems tab -->
        <div
          v-show="activeBottomTab === 'problems'"
          class="problems-list"
          ref="problemsList"
          @contextmenu.prevent="onProblemsContextMenu($event, null)"
        >
          <div
            v-for="(problem, i) in problems"
            :key="i"
            class="problem-row"
            @click="gotoProblem(problem)"
            @contextmenu.prevent.stop="onProblemsContextMenu($event, problem)"
          >
            <span class="problem-icon" :class="problem.severityClass">{{ problem.icon }}</span>
            <span class="problem-message">{{ problem.message }}</span>
            <span v-if="problem.code" class="problem-code">{{ problem.code }}</span>
            <span class="problem-location">[Ln {{ problem.startLineNumber }}, Col {{ problem.startColumn }}]</span>
          </div>
          <div v-if="problems.length === 0" class="problems-empty">{{ t('No problems detected.') }}</div>
        </div>
        <!-- Output tab -->
        <div
          v-show="activeBottomTab === 'output'"
          class="output-list"
          ref="outputList"
          @contextmenu.prevent="onOutputContextMenu($event, null)"
        >
          <div
            v-for="(line, i) in filteredOutputLines"
            :key="i"
            class="output-row"
            :class="line.level"
            @contextmenu.prevent.stop="onOutputContextMenu($event, line)"
          >
            <span class="output-timestamp">{{ line.time }}</span>
            <span class="output-level">{{ line.label }}</span>
            <span class="output-message">{{ line.message }}</span>
          </div>
          <div v-if="filteredOutputLines.length === 0" class="problems-empty">{{ t('No output on this channel yet.') }}</div>
        </div>
      </div>

    </div>

    <!-- Editor ↔ results divider. Nothing to resize in UI mode. -->
    <div
      v-if="previewVisible && !uiModeFullscreen"
      class="pane-divider"
      :class="{ dragging: draggingPreviewDivider }"
      @mousedown="onPreviewDividerMouseDown"
      title="Drag to resize"
      role="separator"
      aria-orientation="vertical"
    ></div>

    <!-- Rows the input form and its report in UI mode; `display: contents` otherwise. -->
    <div class="preview-area">
    <div v-if="previewVisible" class="preview-pane" :class="{ fullscreen: uiModeFullscreen }" :style="previewPaneStyle()">
      <!-- One preview iframe per editor group. allow-same-origin is deliberately
           absent: with allow-scripts it would hand untrusted worksheet HTML this
           window's origin. postMessage is the only channel — see injectPreviewAgent. -->
      <!-- Find-in-preview; opened by Ctrl+F or the preview context menu. -->
      <div v-if="previewFind" class="preview-find" @contextmenu.prevent>
        <input
          ref="previewFindInput"
          class="preview-find-input"
          type="text"
          placeholder="Find in preview"
          v-model="previewFind.query"
          @input="applyPreviewSearch"
          @keydown.enter.exact.prevent="previewFindStep(1)"
          @keydown.shift.enter.prevent="previewFindStep(-1)"
          @keydown.esc.prevent="closePreviewFind"
        />
        <span class="preview-find-count">
          {{ previewFind.total > 0 ? `${previewFind.current + 1}/${previewFind.total}` : (previewFind.query ? '0/0' : '') }}
        </span>
        <button class="preview-find-btn" :disabled="previewFind.total === 0" title="Previous match (Shift+Enter)" @click="previewFindStep(-1)">↑</button>
        <button class="preview-find-btn" :disabled="previewFind.total === 0" title="Next match (Enter)" @click="previewFindStep(1)">↓</button>
        <button class="preview-find-btn" title="Close (Esc)" @click="closePreviewFind">✕</button>
      </div>

      <div class="preview-frames">
        <template v-for="(group, gi) in visibleGroups" :key="'pv-' + group.id">
          <div
            class="preview-buffers"
            :class="{ 'active-group': group.id === activeGroupId && isSplit && !uiModeFullscreen }"
            :style="previewGroupStyle(gi)"
          >
            <iframe
              v-for="slot in [0, 1]"
              :key="slot"
              class="preview-frame"
              :class="{ 'preview-frame-back': slot !== frontIndex(group.id) }"
              :inert="bufferInert(group.id, slot)"
              :ref="el => setPreviewRef(group.id, slot, el)"
              sandbox="allow-scripts"
            ></iframe>
          </div>
          <div
            v-if="gi === 0 && isSplit && !uiModeFullscreen"
            class="group-divider"
            :class="{ dragging: draggingEditorDivider }"
            @mousedown="onEditorDividerMouseDown"
            role="separator"
            aria-orientation="horizontal"
          ></div>
        </template>
        <div
          v-if="previewLoading"
          class="preview-loading-overlay"
          :class="{ 'preview-dark': previewTheme === 'dark' }"
        >
          <div class="preview-spinner"></div>
          <span>{{ t('Calculating…') }}</span>
        </div>
      </div>
    </div>

    <!-- Draggable divider between the input form and its report companion. -->
    <div
      v-if="uiModeFullscreen && uiPrintVisible"
      class="pane-divider"
      :class="{ dragging: draggingUiPrintDivider }"
      @mousedown="onUiPrintDividerMouseDown"
      title="Drag to resize"
      role="separator"
      aria-orientation="vertical"
    ></div>

    <!-- Report companion to the input form: the print layout with entered values applied. -->
    <div v-if="uiModeFullscreen && uiPrintVisible" class="preview-pane ui-print-pane" :style="uiPrintPaneStyle()">
      <div class="preview-frames">
        <div v-if="activeGroup" class="preview-buffers" :style="{ flex: '1 1 0', minHeight: '0' }">
          <iframe
            v-for="slot in [0, 1]"
            :key="slot"
            class="preview-frame"
            :class="{ 'preview-frame-back': slot !== frontIndex(UI_PRINT_FRAME + activeGroup.id) }"
            :inert="bufferInert(UI_PRINT_FRAME + activeGroup.id, slot)"
            :ref="el => setUiPrintRef(activeGroup.id, slot, el)"
            sandbox="allow-scripts"
          ></iframe>
        </div>
      </div>
    </div>
    </div><!-- /.preview-area -->
      </div><!-- /.document-panes -->
    </div><!-- /.work-area -->

    <template v-if="isDesktop">
      <div
        v-show="agentChat.panelOpen"
        class="resize-handle agent-resize-handle"
        :class="{ dragging: draggingAgentDivider }"
        @mousedown="onAgentHandleMouseDown"
        title="Drag to resize"
        role="separator"
        aria-orientation="vertical"
      ></div>
      <AgentChatPanel v-show="agentChat.panelOpen" :style="{ width: agentPanelWidth + 'px' }" @close="setPanelOpen(false)" />
      <AgentDiffModal
        v-if="agentChat.pendingEdit"
        :key="agentChat.pendingEdit.requestId"
        :title="agentChat.pendingEdit.title"
        :summary="agentChat.pendingEdit.summary"
        :original="agentChat.pendingEdit.original"
        :modified="agentChat.pendingEdit.modified"
        @resolve="resolveEdit"
      />
      <AgentDiffModal
        v-else-if="agentChat.reviewChange"
        :key="agentChat.reviewChange.key"
        review
        :title="agentChat.reviewChange.title"
        summary=""
        :original="agentChat.reviewChange.baseline"
        :modified="agentChat.reviewChange.current"
        @revert="revertChange(agentChat.reviewChange.key)"
        @keep="keepChange(agentChat.reviewChange.key)"
        @close="closeChangeDiff"
      />
    </template>

    <!-- Replaces the broken native WebView menu (see injectLineLinks). Viewport
         coordinates, and outside the editor pane, which UI mode hides. -->
    <div
      v-if="previewContextMenu"
      class="tab-context-menu"
      :style="{ left: previewContextMenu.x + 'px', top: previewContextMenu.y + 'px' }"
      @mousedown.stop
      @click.stop
    >
      <template v-if="previewContextMenu.uiHistory">
        <button
          class="context-menu"
          :disabled="!previewContextMenu.uiHistory.undo"
          @click="onPreviewUiHistory('uiUndo')"
        >{{ t('Undo (Ctrl+Z)') }}</button>
        <button
          class="context-menu"
          :disabled="!previewContextMenu.uiHistory.redo"
          @click="onPreviewUiHistory('uiRedo')"
        >{{ t('Redo (Ctrl+Y)') }}</button>
      </template>
      <button
        v-if="previewContextMenu.editable"
        class="context-menu"
        @click="onPreviewClipboard('cut')"
      >{{ t('Cut (Ctrl+X)') }}</button>
      <button
        class="context-menu"
        :disabled="!previewContextMenu.selection && !previewContextMenu.editable"
        @click="onPreviewClipboard('copy')"
      >{{ t('Copy (Ctrl+C)') }}</button>
      <button
        v-if="previewContextMenu.editable"
        class="context-menu"
        @click="onPreviewClipboard('paste')"
      >{{ t('Paste (Ctrl+V)') }}</button>
      <button class="context-menu" @click="onFindInPreview">{{ t('Find… (Ctrl+F)') }}</button>
      <button v-if="onOpenFullHtmlRequest" class="context-menu" @click="onOpenFullHtml">{{ t('Open Full HTML') }}</button>
    </div>

    <!-- HTML modal rather than a native dialog, for web/desktop consistency. -->
    <div v-if="confirmState" class="modal-backdrop" @click.self="resolveConfirm('cancel')">
      <div class="modal-card" role="dialog" aria-modal="true">
        <div class="modal-title">{{ confirmState.title }}</div>
        <div class="modal-message">{{ confirmState.message }}</div>
        <div class="modal-actions">
          <button class="modal-btn" @click="resolveConfirm('yes')">{{ confirmState.yesLabel }}</button>
          <button class="modal-btn secondary" @click="resolveConfirm('no')">{{ confirmState.noLabel }}</button>
          <button class="modal-btn secondary" @click="resolveConfirm('cancel')">{{ t('Cancel') }}</button>
        </div>
      </div>
    </div>

    <!-- The target comes from the worksheet: shown as text, opened only by choice. -->
    <div v-if="openLinkState" class="modal-backdrop" @click.self="resolveOpenLink(false)">
      <div class="modal-card" role="dialog" aria-modal="true">
        <template v-if="openLinkState.mode === 'file'">
          <div class="modal-title">{{ t('Open this file?') }}</div>
          <div class="modal-message">This path comes from the worksheet. Your system will choose the application that opens it.</div>
        </template>
        <template v-else>
          <div class="modal-title">{{ t('Open external link?') }}</div>
          <div class="modal-message">This link comes from the worksheet and will open in your browser.</div>
        </template>
        <div class="modal-url">{{ openLinkState.url }}</div>
        <div class="modal-actions">
          <button class="modal-btn" @click="resolveOpenLink(true)">
            {{ openLinkState.mode === 'file' ? 'Open File' : 'Open in Browser' }}
          </button>
          <button class="modal-btn secondary" @click="resolveOpenLink(false)">Cancel</button>
        </div>
      </div>
    </div>

    <FileConflictDialog
      v-if="fileConflictState"
      :key="fileConflictState.filePath"
      :title="fileConflictState.title"
      :file-path="fileConflictState.filePath"
      :mine="fileConflictState.mine"
      :theirs="fileConflictState.theirs"
      @resolve="resolveFileConflict"
    />

    <!-- Single-select list modal (VS Code QuickPick analog). -->
    <div v-if="quickPickState" class="modal-backdrop" @click.self="resolveQuickPick(null)">
      <div class="modal-card quick-pick-card" role="dialog" aria-modal="true">
        <div class="modal-title">{{ quickPickState.title }}</div>
        <div v-if="quickPickState.placeholder" class="modal-message">{{ quickPickState.placeholder }}</div>
        <div class="quick-pick-list">
          <button
            v-for="(opt, i) in quickPickState.options"
            :key="i"
            class="quick-pick-option"
            @click="resolveQuickPick(i)"
          >
            <div class="quick-pick-option-label">{{ opt.label }}</div>
            <div v-if="opt.detail" class="quick-pick-option-detail">{{ opt.detail }}</div>
          </button>
        </div>
        <div class="modal-actions">
          <button class="modal-btn secondary" @click="resolveQuickPick(null)">Cancel</button>
        </div>
      </div>
    </div>
  </div>
  <!-- Status bar -->
  <div v-show="!uiModeFullscreen" class="status-bar" @contextmenu.prevent>
    <span class="status-problems" @click="openBottomTab('problems')">
      <svg class="status-icon lintError" viewBox="0 0 16 16" aria-hidden="true">
        <path d="M16 8A8 8 0 1 1 0 8a8 8 0 0 1 16 0zM5.354 4.646a.5.5 0 1 0-.708.708L7.293 8l-2.647 2.646a.5.5 0 0 0 .708.708L8 8.707l2.646 2.647a.5.5 0 0 0 .708-.708L8.707 8l2.647-2.646a.5.5 0 0 0-.708-.708L8 7.293z"/>
      </svg> {{ errorCount }}
      <svg class="status-icon warning" viewBox="0 0 16 16" aria-hidden="true">
        <path d="M8.982 1.566a1.13 1.13 0 0 0-1.964 0L.165 13.233c-.457.778.091 1.767.982 1.767h13.706c.891 0 1.44-.99.982-1.767zM8 5c.535 0 .954.462.9.995l-.35 3.507a.552.552 0 0 1-1.1 0L7.1 5.995A.905.905 0 0 1 8 5m.002 6a1 1 0 1 1 0 2 1 1 0 0 1 0-2"/>
      </svg> {{ warningCount }}
      <svg class="status-icon info" viewBox="0 0 16 16" aria-hidden="true">
        <path d="M8 16A8 8 0 1 0 8 0a8 8 0 0 0 0 16m.93-9.412-1 4.705c-.07.34.029.533.304.533.194 0 .487-.07.686-.246l-.088.416c-.287.346-.92.598-1.465.598-.703 0-1.002-.422-.808-1.319l.738-3.468c.064-.293.006-.399-.287-.47l-.451-.081.082-.381 2.29-.287zM8 5.5a1 1 0 1 1 0-2 1 1 0 0 1 0 2"/>
      </svg> {{ infoCount }}
    </span>
    <span class="status-output" @click="openBottomTab('output')">{{ t('Output') }}</span>
    <span class="spacer"></span>
    <span v-if="serverStatus !== 'connected'" class="status-server" :class="serverStatus" :title="serverStatusTitle">
      ● {{ serverStatusLabel }}
    </span>
    <button
      v-if="isDesktop"
      class="status-agent"
      :class="{ active: agentChat.panelOpen }"
      :title="t('Toggle {name} chat', { name: providerName() })"
      :aria-label="t('Toggle {name} chat', { name: providerName() })"
      :aria-pressed="agentChat.panelOpen"
      @click.stop="setPanelOpen(!agentChat.panelOpen)"
    >
      <svg class="status-icon" viewBox="0 0 16 16" aria-hidden="true">
        <path d="M6.5 3.25c.45 3.3 2.2 5.4 6 6.25-3.8.85-5.55 2.95-6 6.25-.45-3.3-2.2-5.4-6-6.25 3.8-.85 5.55-2.95 6-6.25M12.25.5c.25 1.75 1.05 2.75 3 3.25-1.95.5-2.75 1.5-3 3.25-.25-1.75-1.05-2.75-3-3.25 1.95-.5 2.75-1.5 3-3.25"/>
      </svg>
    </button>
  </div>
  <Teleport v-if="zoomTarget" :to="zoomTarget">
    <Transition name="zoom-heads-up-display" @after-leave="zoomTarget = null">
      <output v-if="zoomText" class="zoom-heads-up-display">{{ zoomText }}</output>
    </Transition>
  </Teleport>
</template>

<script setup lang="ts">
import { zoom, EDITOR_FONT_SIZES_PT, PREVIEW_ZOOM_LEVELS_PERCENT } from 'calcpad-frontend/vue/zoom'
import { useI18n } from 'vue-i18n'
import { ref, shallowRef, computed, nextTick, watch, onMounted, onBeforeUnmount } from 'vue'
import DesktopTitleBar from './components/DesktopTitleBar.vue'
import DocumentTabStrip from './components/DocumentTabStrip.vue'
import AgentChatPanel from './components/AgentChatPanel.vue'
import AgentDiffModal from './components/AgentDiffModal.vue'
import { agentChat, closeChangeDiff, keepChange, providerName, resolveEdit, revertChange, setPanelOpen } from './services/agent-chat'
import FileConflictDialog from './components/FileConflictDialog.vue'
import type { FileConflictChoice } from './services/file-change-tracker'
import RefreshIcon from 'calcpad-frontend/vue/components/RefreshIcon.vue'
import SidebarIcon from 'calcpad-frontend/vue/components/SidebarIcon.vue'
import {
  extractBodyHtml,
  isCompiledPath,
  pathBasename,
  parseScrollState,
  previewDiagnosticsScript,
  scrollAnchorScript,
  consoleRelayGuardScript,
  shouldLog,
  DISPLAY_LOG_LEVEL,
  truncateForOutput,
  BACK_BUFFER_CLEAR_CHARS,
  MAX_HTML_MIRROR_CHARS,
  DEFAULT_CONSOLE_MESSAGES_PER_DOCUMENT,
  MIN_CONSOLE_MESSAGES_PER_DOCUMENT,
  hasPauseSteps,
  type UiPauseState,
  type UiHistoryState,
  type PreviewScrollState,
  type ServerStatus,
  type DisplayLogLevel,
} from 'calcpad-frontend'
import type { ResultMode, WorkspaceLayout } from './services/workspace-state'
import { navigationDirection } from './editor/navigation-history'
import { getCurrentWindow } from '@tauri-apps/api/window'

const { t } = useI18n()

const props = withDefaults(defineProps<{ isDesktop?: boolean }>(), { isDesktop: false })
const autoRunEnabled = ref(true)
function setAutoRunEnabled(enabled: boolean): void { autoRunEnabled.value = enabled }
const windowTitle = ref('CalcpadCE')
const onCommandRequest = ref<((id: string) => void) | null>(null)
function setWindowTitle(title: string): void { windowTitle.value = title }
const draggedFileNames = ref<string[]>([])
let unlistenFileDrag: (() => void) | undefined

export interface ProblemItem {
  severity: number
  severityClass: string
  icon: string
  message: string
  code: string
  startLineNumber: number
  startColumn: number
  endLineNumber: number
  endColumn: number
}

// Result mode is shared across groups; onGotoProblem targets the active one.
const onGotoProblem = ref<((problem: ProblemItem) => void) | null>(null)
const onPreviewToggled = ref<((visible: boolean) => void) | null>(null)
const onResultModeChanged = ref<((mode: ResultMode) => void) | null>(null)
const resultMode = ref<ResultMode>('preview')

// #UI values entered but not yet written into the document source.
const uiOverridesDirty = ref(false)
const onSaveUiOverridesRequest = ref<(() => void) | null>(null)
// Asked before the input form closes; false keeps it open.
const onExitUiModeRequest = ref<(() => Promise<boolean>) | null>(null)
// #pause steps of the input form; null when it has none.
const uiPause = ref<UiPauseState | null>(null)
const onUiPauseStepRequest = ref<((direction: 'next' | 'previous') => void) | null>(null)
// Undo/redo of the input form's values, for its context menu and datagrid menu.
const uiHistoryStateProvider = ref<((groupId: string) => UiHistoryState | null) | null>(null)

/** UI mode hands the whole window to the input form; only the tab strip stays. */
const uiModeFullscreen = computed(() => previewVisible.value && resultMode.value === 'ui')

// The report pane beside the input form.
const uiPrintVisible = ref(false)
const onUiPrintToggled = ref<((visible: boolean) => void) | null>(null)

// ---- Tab strip / editor groups ----
export interface TabUiState {
  id: string
  title: string
  filePath: string | null
  dirty: boolean
  isActive: boolean
}

interface GroupUi {
  id: string
  tabs: TabUiState[]
  problems: ProblemItem[]
  errorCount: number
  warningCount: number
  infoCount: number
}

function emptyGroup(id: string): GroupUi {
  return { id, tabs: [], problems: [], errorCount: 0, warningCount: 0, infoCount: 0 }
}

// Seed with the primary group. main.ts adds a second on split.
const groups = ref<GroupUi[]>([emptyGroup('g0')])
const activeGroupId = ref<string>('g0')

const isSplit = computed(() => groups.value.length > 1)
const tabCount = computed(() => groups.value.reduce((count, group) => count + group.tabs.length, 0))
const activeGroup = computed(() => groups.value.find(g => g.id === activeGroupId.value) ?? groups.value[0])
const activeDocumentCanSave = computed(() => {
  const tab = activeGroup.value.tabs.find(tab => tab.isActive)
  return !!tab && (tab.dirty || tab.filePath === null)
})

/** A compiled worksheet has no readable source, so input is the only mode offered. */
const COMPILED_RESULT_MODES: ResultMode[] = ['ui']
const activeTabIsCompiled = computed(() => {
  const filePath = activeGroup.value?.tabs.find(t => t.isActive)?.filePath
  return !!filePath && isCompiledPath(filePath)
})
function resultModeAvailable(mode: ResultMode): boolean {
  return !activeTabIsCompiled.value || COMPILED_RESULT_MODES.includes(mode)
}
const problems = computed(() => activeGroup.value?.problems ?? [])
const errorCount = computed(() => activeGroup.value?.errorCount ?? 0)
const warningCount = computed(() => activeGroup.value?.warningCount ?? 0)
const infoCount = computed(() => activeGroup.value?.infoCount ?? 0)
const activeGroupLabel = computed(() => {
  const i = groups.value.findIndex(g => g.id === activeGroupId.value)
  return i === 0 ? 'Top' : 'Bottom'
})

// DOM registries main.ts reads to build each group's editor and preview.
const editorEls = new Map<string, HTMLElement>()
// Two stacked iframes: a render lands in the back one and comes forward once painted.
type FramePair = [HTMLIFrameElement | null, HTMLIFrameElement | null]
const previewEls = new Map<string, FramePair>()
// Iframes of the report pane shown beside the input form in UI mode.
const uiPrintEls = new Map<string, FramePair>()
const frontBuffer = ref<Record<string, 0 | 1>>({})
const loadingBuffer = ref<Record<string, 0 | 1>>({})
// Last full (unstripped) HTML rendered per group, kept for "Open Full HTML".
const previewHtmlByGroup = new Map<string, string>()
// Position within each frame's #UI form. Held here because srcdoc gives every render a
// fresh browsing context, with no sessionStorage on an opaque origin.
const uiPositionByFrame = new Map<string, unknown>()
// Scroll position per frame *and* document, so a re-render returns but a tab switch
// starts at the top. Anchor-based rather than an offset — see scroll-anchor.ts.
const scrollByFrameDoc = new Map<string, PreviewScrollState>()
const docKeyByFrame = new Map<string, string>()

function scrollKey(frameId: string, docKey: string): string {
  return frameId + ' ' + docKey
}

function setEditorRef(id: string, el: unknown): void {
  if (el instanceof HTMLElement) editorEls.set(id, el)
  else editorEls.delete(id)
}

function setFrameRef(map: Map<string, FramePair>, id: string, slot: number, el: unknown): void {
  const pair = map.get(id) ?? [null, null] as FramePair
  pair[slot === 0 ? 0 : 1] = el instanceof HTMLIFrameElement ? el : null
  if (pair[0] || pair[1]) map.set(id, pair)
  else map.delete(id)
}
function setPreviewRef(id: string, slot: number, el: unknown): void {
  setFrameRef(previewEls, id, slot, el)
}
function setUiPrintRef(id: string, slot: number, el: unknown): void {
  setFrameRef(uiPrintEls, id, slot, el)
}

function framePair(frameId: string): FramePair | undefined {
  return frameId.startsWith(UI_PRINT_FRAME)
    ? uiPrintEls.get(frameId.slice(UI_PRINT_FRAME.length))
    : previewEls.get(frameId)
}
function frontIndex(frameId: string): 0 | 1 {
  return frontBuffer.value[frameId] ?? 0
}
function frontFrame(frameId: string): HTMLIFrameElement | null {
  return framePair(frameId)?.[frontIndex(frameId)] ?? null
}
// Keeps Tab out of a buffer the user has been moved off. The one mid-render is left
// alone — inert would swallow the #UI script's focus restore.
function bufferInert(frameId: string, slot: number): boolean {
  return slot !== frontIndex(frameId) && slot !== loadingBuffer.value[frameId]
}
function getEditorContainer(id: string): HTMLElement | null {
  return editorEls.get(id) ?? null
}

// ---- Split ratio (top group's fraction of the stack height) ----
const editorSplitRatio = ref<number>(0.5)
const draggingEditorDivider = ref(false)

/** UI mode renders only the active group: the input form is a single-document view. */
const visibleGroups = computed(() =>
  uiModeFullscreen.value ? [activeGroup.value].filter(Boolean) : groups.value)

function previewGroupStyle(index: number): Record<string, string> {
  if (uiModeFullscreen.value) return { flex: '1 1 0', minHeight: '0' }
  return editorGroupStyle(index)
}

function editorGroupStyle(index: number): Record<string, string> {
  // Only the tab strip is left in UI mode, so the group hugs it instead of filling.
  if (uiModeFullscreen.value) return { flex: '0 0 auto', minHeight: '0' }
  if (!isSplit.value) return { flex: '1 1 0', minHeight: '0' }
  if (index === 0) return { flex: `0 0 ${editorSplitRatio.value * 100}%`, minHeight: '0' }
  return { flex: '1 1 0', minHeight: '0' }
}

function onEditorDividerMouseDown(e: MouseEvent): void {
  e.preventDefault()
  draggingEditorDivider.value = true
  const divider = e.currentTarget as HTMLElement
  const container = divider.closest('.document-panes') as HTMLElement
  const rect = container.getBoundingClientRect()
  const tabStrip = container.querySelector('.tab-strip') as HTMLElement
  const panel = container.querySelector('.bottom-panel') as HTMLElement | null
  const availableHeight = rect.height - divider.offsetHeight - tabStrip.offsetHeight - (panel?.offsetHeight ?? 0)
  const onMove = (ev: MouseEvent) => {
    const frac = (ev.clientY - rect.top) / availableHeight
    editorSplitRatio.value = Math.min(0.85, Math.max(0.15, frac))
  }
  const onUp = () => {
    draggingEditorDivider.value = false
    window.removeEventListener('mousemove', onMove)
    window.removeEventListener('mouseup', onUp)
  }
  window.addEventListener('mousemove', onMove)
  window.addEventListener('mouseup', onUp)
}

// ---- Pane split ratios (editor ↔ results, and input form ↔ report) ----
const PANE_RATIO_MIN = 0.15
const PANE_RATIO_MAX = 0.85

function loadPaneRatio(key: string, fallback: number): number {
  const raw = parseFloat(localStorage.getItem(key) ?? '')
  if (!Number.isFinite(raw)) return fallback
  return Math.min(PANE_RATIO_MAX, Math.max(PANE_RATIO_MIN, raw))
}

const previewWidthRatio = ref<number>(loadPaneRatio('calcpad.previewWidthRatio', 0.45))
const draggingPreviewDivider = ref(false)
const uiPrintWidthRatio = ref<number>(loadPaneRatio('calcpad.uiPrintWidthRatio', 0.5))
const draggingUiPrintDivider = ref(false)

// Drives `.app-layout.resizing`, which kills pointer-events on the iframes: a cursor
// crossing into one mid-drag would otherwise steal the mousemove/mouseup.
const isAnyDividerDragging = computed(() =>
  isResizing.value || draggingEditorDivider.value || draggingPreviewDivider.value || draggingUiPrintDivider.value
  || draggingAgentDivider.value)

function previewPaneStyle(): Record<string, string> | undefined {
  if (uiModeFullscreen.value) {
    return uiPrintVisible.value ? { flex: `0 0 ${(1 - uiPrintWidthRatio.value) * 100}%` } : undefined
  }
  return isSplit.value ? undefined : { width: `${previewWidthRatio.value * 100}%` }
}

function uiPrintPaneStyle(): Record<string, string> {
  return { flex: `0 0 ${uiPrintWidthRatio.value * 100}%` }
}

function onPreviewDividerMouseDown(e: MouseEvent): void {
  e.preventDefault()
  draggingPreviewDivider.value = true
  const container = (e.currentTarget as HTMLElement).closest('.document-panes') as HTMLElement | null
  if (!container) return
  const rect = container.getBoundingClientRect()
  let moved = false
  const onMove = (ev: MouseEvent) => {
    moved = true
    const frac = (rect.right - ev.clientX) / rect.width
    previewWidthRatio.value = Math.min(PANE_RATIO_MAX, Math.max(PANE_RATIO_MIN, frac))
  }
  const onUp = () => {
    draggingPreviewDivider.value = false
    window.removeEventListener('mousemove', onMove)
    window.removeEventListener('mouseup', onUp)
    if (moved) localStorage.setItem('calcpad.previewWidthRatio', String(previewWidthRatio.value))
  }
  window.addEventListener('mousemove', onMove)
  window.addEventListener('mouseup', onUp)
}

function onUiPrintDividerMouseDown(e: MouseEvent): void {
  e.preventDefault()
  draggingUiPrintDivider.value = true
  const container = (e.currentTarget as HTMLElement).parentElement
  if (!container) return
  const rect = container.getBoundingClientRect()
  let moved = false
  const onMove = (ev: MouseEvent) => {
    moved = true
    const frac = (rect.right - ev.clientX) / rect.width
    uiPrintWidthRatio.value = Math.min(PANE_RATIO_MAX, Math.max(PANE_RATIO_MIN, frac))
  }
  const onUp = () => {
    draggingUiPrintDivider.value = false
    window.removeEventListener('mousemove', onMove)
    window.removeEventListener('mouseup', onUp)
    if (moved) localStorage.setItem('calcpad.uiPrintWidthRatio', String(uiPrintWidthRatio.value))
  }
  window.addEventListener('mousemove', onMove)
  window.addEventListener('mouseup', onUp)
}

// ---- Group lifecycle (driven by main.ts) ----
const onSplitRequest = ref<(() => void) | null>(null)
const onCloseGroupRequest = ref<((groupId: string) => void) | null>(null)
const onGroupFocusRequest = ref<((groupId: string) => void) | null>(null)
const onRunRequest = ref<(() => void) | null>(null)

function onRunPreview(): void {
  onRunRequest.value?.()
}

function addGroup(id: string, atTop = false): void {
  if (groups.value.some(g => g.id === id)) return
  if (atTop) groups.value.unshift(emptyGroup(id))
  else groups.value.push(emptyGroup(id))
}
function removeGroup(id: string): void {
  const idx = groups.value.findIndex(g => g.id === id)
  if (idx < 0) return
  groups.value.splice(idx, 1)
  editorEls.delete(id)
  previewEls.delete(id)
  delete frontBuffer.value[id]
  delete frontBuffer.value[UI_PRINT_FRAME + id]
  delete loadingBuffer.value[id]
  delete loadingBuffer.value[UI_PRINT_FRAME + id]
  uiPositionByFrame.delete(id)
  uiPositionByFrame.delete(UI_PRINT_FRAME + id)
  docKeyByFrame.delete(id)
  docKeyByFrame.delete(UI_PRINT_FRAME + id)
  for (const key of [...scrollByFrameDoc.keys()]) {
    if (key.startsWith(id + ' ') || key.startsWith(UI_PRINT_FRAME + id + ' ')) {
      scrollByFrameDoc.delete(key)
    }
  }
  if (activeGroupId.value === id) {
    activeGroupId.value = groups.value[0]?.id ?? 'g0'
  }
}
function setActiveGroup(id: string): void {
  if (groups.value.some(g => g.id === id)) activeGroupId.value = id
}
function groupIds(): string[] {
  return groups.value.map(g => g.id)
}

function onToggleSplit(): void {
  if (isSplit.value) {
    // Merge closes the bottom group; the top is the primary one.
    const bottom = groups.value[groups.value.length - 1]
    if (bottom) onCloseGroupRequest.value?.(bottom.id)
  } else {
    onSplitRequest.value?.()
  }
}
function onGroupFocus(groupId: string): void {
  if (activeGroupId.value !== groupId) onGroupFocusRequest.value?.(groupId)
}

// ---- Tab-strip callbacks (per group) ----
const onTabActivate = ref<((groupId: string, id: string) => void) | null>(null)
const onTabCloseRequest = ref<((groupId: string, id: string) => void) | null>(null)
const onNewTabRequest = ref<((groupId: string) => void) | null>(null)
const onTabCloseOthersRequest = ref<((groupId: string, id: string) => void) | null>(null)
const onTabCloseAllRequest = ref<((groupId: string) => void) | null>(null)
const onTabOpenContainingFolderRequest = ref<((groupId: string, id: string) => void) | null>(null)
const onTabCopyFullPathRequest = ref<((groupId: string, id: string) => void) | null>(null)
const onTabCopyRelativePathRequest = ref<((groupId: string, id: string) => void) | null>(null)

// Set by the host to use Tauri's native clipboard; falls back to the Web API.
const onCopyTextRequest = ref<((text: string) => void) | null>(null)
// Desktop host only. Its presence marks a WebView whose frames must handle their
// own Ctrl+C/X/V (see injectPreviewAgent).
const onClipboardReadRequest = ref<(() => Promise<string>) | null>(null)

// Opens the rendered HTML as raw text in a new tab. Null hides the button.
const onOpenFullHtmlRequest = ref<((groupId: string, html: string) => void) | null>(null)

interface TabContextMenuState {
  x: number
  y: number
  groupId: string
  tabId: string
  filePath: string | null
}
const tabContextMenu = ref<TabContextMenuState | null>(null)

function setTabs(groupId: string, next: TabUiState[]): void {
  const g = groups.value.find(g => g.id === groupId)
  if (g) g.tabs = next
}

function onTabListWheel(event: WheelEvent): void {
  if (event.ctrlKey || event.deltaX !== 0 || event.deltaY === 0) return
  const tabList = event.currentTarget as HTMLElement
  if (tabList.scrollWidth <= tabList.clientWidth) return
  const step = event.deltaMode === WheelEvent.DOM_DELTA_LINE ? tabList.clientHeight
    : event.deltaMode === WheelEvent.DOM_DELTA_PAGE ? tabList.clientWidth : 1
  event.preventDefault()
  tabList.scrollLeft += event.deltaY * step * 0.3
}

function onTabClick(groupId: string, id: string): void {
  onTabActivate.value?.(groupId, id)
}

function onTabClose(groupId: string, id: string): void {
  onTabCloseRequest.value?.(groupId, id)
}

function onNewTab(groupId: string): void {
  onNewTabRequest.value?.(groupId)
}

function onTabContextMenu(e: MouseEvent, groupId: string, tabId: string): void {
  const tab = groups.value.find(g => g.id === groupId)?.tabs.find(t => t.id === tabId)
  tabContextMenu.value = {
    x: e.clientX,
    y: e.clientY,
    groupId,
    tabId,
    filePath: tab?.filePath ?? null,
  }
}

function closeTabContextMenu(): void {
  tabContextMenu.value = null
}

function onContextClose(): void {
  const m = tabContextMenu.value
  if (!m) return
  onTabCloseRequest.value?.(m.groupId, m.tabId)
  closeTabContextMenu()
}

function onContextCloseOthers(): void {
  const m = tabContextMenu.value
  if (!m) return
  onTabCloseOthersRequest.value?.(m.groupId, m.tabId)
  closeTabContextMenu()
}

function onContextCloseAll(): void {
  const m = tabContextMenu.value
  if (!m) return
  onTabCloseAllRequest.value?.(m.groupId)
  closeTabContextMenu()
}

function onContextOpenContainingFolder(): void {
  const m = tabContextMenu.value
  if (!m) return
  onTabOpenContainingFolderRequest.value?.(m.groupId, m.tabId)
  closeTabContextMenu()
}

function onContextCopyFullPath(): void {
  const m = tabContextMenu.value
  if (!m) return
  onTabCopyFullPathRequest.value?.(m.groupId, m.tabId)
  closeTabContextMenu()
}

function onContextCopyRelativePath(): void {
  const m = tabContextMenu.value
  if (!m) return
  onTabCopyRelativePathRequest.value?.(m.groupId, m.tabId)
  closeTabContextMenu()
}

interface ProblemsContextMenuState {
  x: number
  y: number
  problem: ProblemItem | null
}
const problemsContextMenu = ref<ProblemsContextMenuState | null>(null)

function onProblemsContextMenu(e: MouseEvent, problem: ProblemItem | null): void {
  problemsContextMenu.value = { x: e.clientX, y: e.clientY, problem }
}

function closeProblemsContextMenu(): void {
  problemsContextMenu.value = null
}

const SEVERITY_LABELS: Record<number, string> = { 8: 'Error', 4: 'Warning', 2: 'Info' }

function formatProblem(p: ProblemItem): string {
  const label = SEVERITY_LABELS[p.severity] ?? 'Info'
  const code = p.code ? ` (${p.code})` : ''
  return `[Ln ${p.startLineNumber}, Col ${p.startColumn}] ${label}: ${p.message}${code}`
}

function copyText(text: string): void {
  if (!text) return
  if (onCopyTextRequest.value) onCopyTextRequest.value(text)
  else void navigator.clipboard?.writeText(text)
}

function onCopyProblem(): void {
  const p = problemsContextMenu.value?.problem
  if (p) copyText(formatProblem(p))
  closeProblemsContextMenu()
}

function onCopyAllProblems(): void {
  copyText(problems.value.map(formatProblem).join('\n'))
  closeProblemsContextMenu()
}

interface OutputContextMenuState {
  x: number
  y: number
  line: OutputLine | null
}
const outputContextMenu = ref<OutputContextMenuState | null>(null)

function onOutputContextMenu(e: MouseEvent, line: OutputLine | null): void {
  outputContextMenu.value = { x: e.clientX, y: e.clientY, line }
}

function closeOutputContextMenu(): void {
  outputContextMenu.value = null
}

function formatOutputLine(l: OutputLine): string {
  return `${l.time} ${l.label} ${l.message}`
}

function onCopyOutputLine(): void {
  const l = outputContextMenu.value?.line
  if (l) copyText(formatOutputLine(l))
  closeOutputContextMenu()
}

function onCopyAllOutput(): void {
  copyText(filteredOutputLines.value.map(formatOutputLine).join('\n'))
  closeOutputContextMenu()
}

// ---- Preview context menu + find-in-preview ----
interface PreviewContextMenuState {
  x: number
  y: number
  /** Owning editor group — what find and "Open Full HTML" act on. */
  groupId: string
  /** The frame actually clicked; differs from groupId for a report pane. */
  frameId: string
  selection: string
  editable: boolean
  /** Set only on the input form itself. */
  uiHistory: UiHistoryState | null
}
const previewContextMenu = ref<PreviewContextMenuState | null>(null)

function closePreviewContextMenu(): void {
  previewContextMenu.value = null
}

/** Asked of the frame, which flushes pending grid edits before posting it back. */
function onPreviewUiHistory(op: 'uiUndo' | 'uiRedo'): void {
  const frameId = previewContextMenu.value?.frameId
  closePreviewContextMenu()
  if (frameId) postToPreviewFrame(frameId, { type: 'cpdUiHistory', op })
}

function onPreviewClipboard(action: PreviewClipboardAction): void {
  const frameId = previewContextMenu.value?.frameId
  closePreviewContextMenu()
  if (frameId) void runPreviewClipboardAction(frameId, action)
}

// ---- Clipboard inside the preview (#UI input form) ----
type PreviewClipboardAction = 'cut' | 'copy' | 'paste'

// Frames are addressed by group; the report pane shares its group's id, hence the prefix.
const UI_PRINT_FRAME = 'ui-print:'

function clipboardFrame(frameId: string): HTMLIFrameElement | null {
  return frontFrame(frameId)
}

async function readClipboardText(): Promise<string> {
  if (onClipboardReadRequest.value) return await onClipboardReadRequest.value()
  try { return await navigator.clipboard.readText() } catch { return '' }
}

/** Sends a command to a preview frame's injected agent. See injectPreviewAgent. */
function postToPreviewFrame(frameId: string, message: Record<string, unknown>): void {
  // An opaque origin leaves '*' as the only targetOrigin. Safe outbound: these
  // commands carry no secrets; the inbound check is in onPreviewWindowMessage.
  clipboardFrame(frameId)?.contentWindow?.postMessage(message, '*')
}

/**
 * Clipboard action against whatever the frame has focused, which the desktop WebView
 * otherwise leaves inert. The frame does the work; reaching its DOM from here would
 * need allow-same-origin.
 */
async function runPreviewClipboardAction(frameId: string, action: PreviewClipboardAction): Promise<void> {
  const text = action === 'paste' ? await readClipboardText() : undefined
  if (action === 'paste' && !text) return
  if (action !== 'paste') armClipboardCopy(frameId)
  postToPreviewFrame(frameId, { type: 'cpdClipboardExec', action, text })
}

// A copy/cut reply is only honoured just after the host asked for one — otherwise a
// worksheet could post previewClipboardText on a timer and own the clipboard.
const clipboardCopyArmed = new Map<string, number>()
const CLIPBOARD_REPLY_WINDOW_MS = 2000

function armClipboardCopy(frameId: string): void {
  clipboardCopyArmed.set(frameId, performance.now())
}

function takeClipboardCopyArmed(frameId: string): boolean {
  const at = clipboardCopyArmed.get(frameId)
  clipboardCopyArmed.delete(frameId)
  return at !== undefined && performance.now() - at < CLIPBOARD_REPLY_WINDOW_MS
}

// One Ctrl+V can arrive twice (frame key handler + host accelerator). Only the
// key-driven routes are deduplicated; a context-menu click is always meant.
let lastPreviewClipboard = { action: '', at: 0 }

function isRepeatedPreviewClipboard(action: PreviewClipboardAction): boolean {
  const at = performance.now()
  const repeated = action === lastPreviewClipboard.action && at - lastPreviewClipboard.at < 250
  lastPreviewClipboard = { action, at }
  return repeated
}

/** Routes the host's Edit menu into a focused preview/report frame; false if none is. */
function runFocusedPreviewClipboardAction(action: PreviewClipboardAction): boolean {
  const focused = document.activeElement
  for (const groupId of previewEls.keys()) {
    if (frontFrame(groupId) !== focused) continue
    if (!isRepeatedPreviewClipboard(action)) void runPreviewClipboardAction(groupId, action)
    return true
  }
  for (const groupId of uiPrintEls.keys()) {
    const frameId = UI_PRINT_FRAME + groupId
    if (frontFrame(frameId) !== focused) continue
    if (!isRepeatedPreviewClipboard(action)) void runPreviewClipboardAction(frameId, action)
    return true
  }
  return false
}

/** Opens the find bar when a preview frame holds focus. Returns false if none does. */
function openFindInFocusedPreview(): boolean {
  const focused = document.activeElement
  for (const groupId of previewEls.keys()) {
    if (frontFrame(groupId) !== focused) continue
    openPreviewFind(groupId)
    return true
  }
  return false
}

function onFindInPreview(): void {
  const groupId = previewContextMenu.value?.groupId
  closePreviewContextMenu()
  openPreviewFind(groupId ?? activeGroupId.value)
}

function onOpenFullHtml(): void {
  const groupId = previewContextMenu.value?.groupId
  closePreviewContextMenu()
  if (!groupId) return
  const html = previewHtmlByGroup.get(groupId)
  if (!html) return
  onOpenFullHtmlRequest.value?.(groupId, html)
}

interface PreviewFindState {
  groupId: string
  query: string
  total: number
  current: number
}
const previewFind = ref<PreviewFindState | null>(null)
const previewFindInput = ref<HTMLInputElement | null>(null)

function openPreviewFind(groupId: string): void {
  // Nothing to search over for a frame with no preview iframe (the report pane).
  if (!previewEls.has(groupId)) return
  const existing = previewFind.value
  previewFind.value = {
    groupId,
    query: existing?.groupId === groupId ? existing.query : '',
    total: 0,
    current: 0,
  }
  void nextTick(() => {
    previewFindInput.value?.focus()
    previewFindInput.value?.select()
    applyPreviewSearch()
  })
}

function closePreviewFind(): void {
  const f = previewFind.value
  if (f) clearPreviewMarks(f.groupId)
  previewFind.value = null
}

// Find runs inside the frame (see injectPreviewAgent); reaching its DOM from here
// would mean allow-same-origin. The host keeps only the counts.
function clearPreviewMarks(groupId: string): void {
  postToPreviewFrame(groupId, { type: 'cpdFindClear' })
}

function applyPreviewSearch(): void {
  const f = previewFind.value
  if (!f) return
  postToPreviewFrame(f.groupId, { type: 'cpdFindApply', query: f.query })
}

function previewFindStep(dir: number): void {
  const f = previewFind.value
  if (!f || f.total === 0) return
  postToPreviewFrame(f.groupId, { type: 'cpdFindStep', dir })
}

/** Applies the match counts a frame reports after running a find command. */
function onPreviewFindResult(groupId: string, total: number, current: number): void {
  const f = previewFind.value
  if (!f || f.groupId !== groupId) return
  f.total = total
  f.current = current
}

function onDocumentInteractionForTabMenu(e: MouseEvent | KeyboardEvent): void {
  if (e instanceof KeyboardEvent && e.key !== 'Escape') return
  closeTabContextMenu()
  closeProblemsContextMenu()
  closeOutputContextMenu()
  closePreviewContextMenu()
}

/**
 * The frame a message came from, or null. `e.origin` is "null" for every sandboxed frame,
 * so window identity is the only meaningful check. Both buffers of a pair count.
 */
function senderFrameId(source: MessageEventSource | null): string | null {
  if (!source) return null
  for (const [groupId, pair] of previewEls) {
    if (pair.some(el => el?.contentWindow === source)) return groupId
  }
  for (const [groupId, pair] of uiPrintEls) {
    if (pair.some(el => el?.contentWindow === source)) return UI_PRINT_FRAME + groupId
  }
  return null
}

/** Exposed so main.ts's own message listener can apply the same check. */
function isPreviewFrameSource(source: MessageEventSource | null): boolean {
  return senderFrameId(source) !== null
}

function onPreviewWindowMessage(e: MessageEvent): void {
  const data = e.data
  if (!data || typeof data.type !== 'string') return
  const frameId = senderFrameId(e.source)
  if (!frameId) return
  // A frame may only speak for itself; a trusted id would let one preview drive another's.
  const groupId = frameId.startsWith(UI_PRINT_FRAME)
    ? frameId.slice(UI_PRINT_FRAME.length)
    : frameId

  if (data.type === 'previewZoomWheel') {
    const frame = frontFrame(frameId)
    if (frame?.contentWindow === e.source) {
      zoom.previewZoomPercent = stepZoom(PREVIEW_ZOOM_LEVELS_PERCENT, zoom.previewZoomPercent, data.up)
      showZoom(frame.parentElement!, zoom.previewZoomPercent + ' %')
    }
    return
  }
  if (data.type === 'cpdFrameReady') {
    resolveFrameReady(e.source)
    return
  }
  if (data.type === 'previewContextMenuDismiss') {
    closePreviewContextMenu()
    return
  }
  if (data.type === 'previewContextMenu') {
    const iframe = clipboardFrame(frameId)
    if (!iframe) return
    const rect = iframe.getBoundingClientRect()
    previewContextMenu.value = {
      x: rect.left + (Number(data.x) || 0),
      y: rect.top + (Number(data.y) || 0),
      groupId,
      frameId,
      selection: typeof data.selection === 'string' ? data.selection : '',
      // Only the frame can see what it has focused.
      editable: data.editable === true,
      uiHistory: resultMode.value === 'ui' && frameId === groupId
        ? uiHistoryStateProvider.value?.(groupId) ?? null
        : null,
    }
    return
  }
  // Replayed on the host window, where main.ts binds app shortcuts. Only a focused
  // frame may send one, so worksheet script can't fire them unprompted.
  if (data.type === 'previewShortcut') {
    const focused = document.activeElement
    if (!(focused instanceof HTMLIFrameElement) || focused.contentWindow !== e.source) return
    window.dispatchEvent(new KeyboardEvent('keydown', {
      key: String(data.key ?? ''),
      code: String(data.code ?? ''),
      ctrlKey: data.ctrlKey === true,
      shiftKey: data.shiftKey === true,
      altKey: data.altKey === true,
      metaKey: data.metaKey === true,
      cancelable: true,
    }))
    return
  }
  if (data.type === 'previewHistoryMouse') {
    if (data.button !== 3 && data.button !== 4) return
    window.dispatchEvent(new MouseEvent('mousedown', { button: data.button, cancelable: true }))
    return
  }
  if (data.type === 'previewClipboardAction') {
    const action = data.action as PreviewClipboardAction
    if (!isRepeatedPreviewClipboard(action)) void runPreviewClipboardAction(frameId, action)
    return
  }
  // Only accepted as the reply to a copy the host just requested.
  if (data.type === 'previewClipboardText') {
    if (!takeClipboardCopyArmed(frameId)) return
    if (typeof data.text === 'string') copyText(data.text)
    return
  }
  if (data.type === 'cpdFindResult') {
    onPreviewFindResult(groupId, Number(data.total) || 0, Number(data.current) || 0)
    return
  }
  if (data.type === 'cpdUiState') {
    if (data.state && typeof data.state === 'object') uiPositionByFrame.set(frameId, data.state)
    return
  }
  if (data.type === 'cpdScrollState') {
    // Only the front buffer speaks for where the user is; a demoted one still settles
    // and would overwrite the new position with its own.
    if (frontFrame(frameId)?.contentWindow !== e.source) return
    const docKey = docKeyByFrame.get(frameId)
    if (docKey === undefined) return
    const state = parseScrollState(data)
    if (state) scrollByFrameDoc.set(scrollKey(frameId, docKey), state)
    return
  }
  if (data.type === 'previewFindOpen') {
    openPreviewFind(groupId)
  }
}

function gotoProblem(problem: ProblemItem): void {
  onGotoProblem.value?.(problem)
}

// Pushed in by main.ts's ConnectionMonitor; this component never probes the server itself.
const serverStatus = ref<ServerStatus>('connecting')
const serverStatusLabel = computed(() =>
  serverStatus.value === 'connected' ? 'Connected'
    : serverStatus.value === 'connecting' ? 'Starting…'
      : 'Disconnected')
// Only the desktop build has the Server menu these name.
const serverStatusTitle = computed(() => {
  if (serverStatus.value === 'connected') return 'Server connected'
  if (serverStatus.value === 'connecting') return 'Server starting…'
  if (!props.isDesktop) return 'Server disconnected — reload the page to reconnect'
  return [
    'Server disconnected',
    'Server ▸ Restart Server — start it again',
    'Server ▸ Show Server Log — see why it stopped',
    'Ctrl+Alt+X — refresh once it is back',
  ].join('\n')
})

function setServerStatus(status: ServerStatus): void {
  serverStatus.value = status
}

const sidebarVisible = ref(true)
const previewVisible = ref(true)
// Groups with an in-flight preview render; drives the "Calculating…" overlay.
const previewLoadingGroups = ref(new Set<string>())
const previewLoading = computed(() => previewLoadingGroups.value.size > 0)
// The rendered document's own theme (main.ts:resolvePreviewTheme); the overlay follows it.
const previewTheme = ref<'light' | 'dark'>('light')
const bottomPanelOpen = ref(false)
const activeBottomTab = ref<'problems' | 'output'>('problems')

export type OutputChannel = 'app' | 'preview' | 'server' | 'html'

export interface OutputLine {
  time: string
  level: string
  label: string
  message: string
  channel: OutputChannel
  /** For the per-group 'preview'/'html' channels: which group emitted it. */
  groupId?: string
}

const OUTPUT_CHANNEL_LABELS: Record<OutputChannel, string> = {
  app: 'CalcpadCE',
  preview: 'Preview Console',
  server: 'Server',
  html: 'HTML Preview Output',
}

const outputLines = ref<OutputLine[]>([])
const outputList = ref<HTMLElement | null>(null)
const activeOutputChannel = ref<OutputChannel>('app')

// 'preview'/'html' are per-group, so filter by the active one; 'app'/'server' are global.
const filteredOutputLines = computed(() =>
  outputLines.value.filter(l =>
    l.channel === activeOutputChannel.value &&
    ((l.channel !== 'preview' && l.channel !== 'html') || !l.groupId || l.groupId === activeGroupId.value)
  )
)

function openBottomTab(tab: 'problems' | 'output'): void {
  if (bottomPanelOpen.value && activeBottomTab.value === tab) {
    bottomPanelOpen.value = false
  } else {
    activeBottomTab.value = tab
    bottomPanelOpen.value = true
  }
}

// Cap on retained output lines per channel; older lines are dropped.
const maxOutputLinesPerChannel = ref<number>(1000)
function trimChannel(channel: OutputChannel): void {
  const cap = maxOutputLinesPerChannel.value
  let excess = 0
  for (const l of outputLines.value) if (l.channel === channel) excess++
  excess -= cap
  if (excess <= 0) return
  let removed = 0
  outputLines.value = outputLines.value.filter(l => {
    if (removed < excess && l.channel === channel) { removed++; return false }
    return true
  })
}
// Baked into each render's injected script, so a change only takes effect on the next.
const maxPreviewConsoleMessages = ref<number>(DEFAULT_CONSOLE_MESSAGES_PER_DOCUMENT)
function setMaxPreviewConsoleMessages(n: number): void {
  if (!Number.isFinite(n) || n < MIN_CONSOLE_MESSAGES_PER_DOCUMENT) return
  maxPreviewConsoleMessages.value = Math.floor(n)
}

function setMaxOutputLines(n: number): void {
  if (!Number.isFinite(n) || n < 10) return
  maxOutputLinesPerChannel.value = Math.floor(n)
  for (const ch of ['app', 'preview', 'server', 'html'] as OutputChannel[]) trimChannel(ch)
}

function appendOutput(
  level: DisplayLogLevel,
  message: string,
  channel: OutputChannel = 'app',
  groupId?: string,
): void {
  // Only diagnostic channels are filtered; 'preview'/'html' carry the worksheet's own output.
  const diagnostic = channel === 'app' || channel === 'server'
  if (diagnostic && !shouldLog(DISPLAY_LOG_LEVEL[level])) return
  const now = new Date()
  const time = now.toLocaleTimeString('en-US', { hour12: false, hour: '2-digit', minute: '2-digit', second: '2-digit' })
  const labels: Record<string, string> = { info: 'INFO', warn: 'WARN', error: 'ERROR', debug: 'DEBUG' }
  // Sampled before the push, or the new line's height masks a user scroll-up.
  const el = outputList.value
  const wasAtBottom = el
    ? (el.scrollHeight - el.scrollTop - el.clientHeight) <= 4
    : true
  outputLines.value.push({ time, level, label: labels[level] ?? level, message, channel, groupId })
  trimChannel(channel)
  const visible = channel === activeOutputChannel.value &&
    ((channel !== 'preview' && channel !== 'html') || !groupId || groupId === activeGroupId.value)
  if (wasAtBottom && visible) {
    nextTick(() => {
      const target = outputList.value
      if (target) target.scrollTop = target.scrollHeight
    })
  }
}

function clearOutput(): void {
  // Per-channel clear, as in VS Code.
  outputLines.value = outputLines.value.filter(l => l.channel !== activeOutputChannel.value)
}

function showOutput(channel: OutputChannel = 'app'): void {
  activeOutputChannel.value = channel
  activeBottomTab.value = 'output'
  bottomPanelOpen.value = true
}

function toggleSidebar(): void {
  sidebarVisible.value = !sidebarVisible.value
}

function showSidebar(): void {
  sidebarVisible.value = true
}

const onLayoutChanged = ref<((layout: WorkspaceLayout) => void) | null>(null)

// Watched, not reported per toggle: several controls flip these directly.
watch([sidebarVisible, previewVisible, bottomPanelOpen, activeBottomTab], () => {
  onLayoutChanged.value?.({
    sidebarVisible: sidebarVisible.value,
    previewVisible: previewVisible.value,
    bottomPanelOpen: bottomPanelOpen.value,
    activeBottomTab: activeBottomTab.value,
  })
})

/** Restores a persisted layout, bypassing `togglePreview`'s input-mode guard. */
function setLayout(layout: WorkspaceLayout): void {
  sidebarVisible.value = layout.sidebarVisible
  previewVisible.value = layout.previewVisible
  bottomPanelOpen.value = layout.bottomPanelOpen
  activeBottomTab.value = layout.activeBottomTab
}

/** Widest a side panel can be dragged before the work area reaches its min-width. */
function maxPanelWidth(panel: HTMLElement, workArea: Element | null): number {
  if (!(workArea instanceof HTMLElement)) return Infinity
  const spare = workArea.offsetWidth - parseFloat(getComputedStyle(workArea).minWidth)
  return panel.offsetWidth + Math.max(0, spare)
}

// ---- Sidebar drag-to-resize ----
const SIDEBAR_MIN = 180
const SIDEBAR_MAX = 600
const SIDEBAR_DEFAULT = 320
const sidebarWidth = ref<number>(loadSidebarWidth())
const isResizing = ref(false)

function loadSidebarWidth(): number {
  const raw = parseInt(localStorage.getItem('calcpad.sidebarWidth') ?? '', 10)
  if (!Number.isFinite(raw)) return SIDEBAR_DEFAULT
  return Math.min(SIDEBAR_MAX, Math.max(SIDEBAR_MIN, raw))
}

function onSidebarHandleMouseDown(e: MouseEvent): void {
  // Collapsed: a click opens it instead of starting a drag.
  if (!sidebarVisible.value) {
    e.preventDefault()
    sidebarVisible.value = true
    return
  }
  e.preventDefault()
  isResizing.value = true
  const handle = e.currentTarget as HTMLElement
  const pane = handle.previousElementSibling as HTMLElement
  const startX = e.clientX
  const startWidth = pane.offsetWidth
  const max = Math.min(SIDEBAR_MAX, maxPanelWidth(pane, handle.nextElementSibling))
  let moved = false

  const onMove = (ev: MouseEvent) => {
    const dx = ev.clientX - startX
    if (!moved && Math.abs(dx) > 2) moved = true
    const next = Math.min(max, Math.max(SIDEBAR_MIN, startWidth + dx))
    sidebarWidth.value = next
  }
  const onUp = () => {
    isResizing.value = false
    window.removeEventListener('mousemove', onMove)
    window.removeEventListener('mouseup', onUp)
    if (moved) {
      localStorage.setItem('calcpad.sidebarWidth', String(sidebarWidth.value))
    }
  }
  window.addEventListener('mousemove', onMove)
  window.addEventListener('mouseup', onUp)
}

// ---- Chat panel drag-to-resize ----
const AGENT_PANEL_MIN = 260
const AGENT_PANEL_MAX = 900
const AGENT_PANEL_WIDTH_KEY = 'calcpad.agentPanelWidth'
const agentPanelWidth = ref<number>(loadAgentPanelWidth())
const draggingAgentDivider = ref(false)

function loadAgentPanelWidth(): number {
  const raw = parseInt(localStorage.getItem(AGENT_PANEL_WIDTH_KEY) ?? '', 10)
  if (!Number.isFinite(raw)) return 380
  return Math.min(AGENT_PANEL_MAX, Math.max(AGENT_PANEL_MIN, raw))
}

function onAgentHandleMouseDown(e: MouseEvent): void {
  e.preventDefault()
  draggingAgentDivider.value = true
  const handle = e.currentTarget as HTMLElement
  const panel = handle.nextElementSibling as HTMLElement
  const startX = e.clientX
  const startWidth = panel.offsetWidth
  const max = Math.min(AGENT_PANEL_MAX, maxPanelWidth(panel, handle.previousElementSibling))
  const onMove = (ev: MouseEvent) => {
    agentPanelWidth.value = Math.min(max, Math.max(AGENT_PANEL_MIN, startWidth - (ev.clientX - startX)))
  }
  const onUp = () => {
    draggingAgentDivider.value = false
    window.removeEventListener('mousemove', onMove)
    window.removeEventListener('mouseup', onUp)
    localStorage.setItem(AGENT_PANEL_WIDTH_KEY, String(agentPanelWidth.value))
  }
  window.addEventListener('mousemove', onMove)
  window.addEventListener('mouseup', onUp)
}

async function togglePreview(): Promise<void> {
  if (previewVisible.value && resultMode.value === 'ui' && !await confirmExitUiMode()) return
  previewVisible.value = !previewVisible.value
  onPreviewToggled.value?.(previewVisible.value)
}

function isPreviewVisible(): boolean {
  return previewVisible.value
}

async function setResultMode(mode: ResultMode): Promise<void> {
  if (resultMode.value === mode) return
  // Guarded here rather than on the buttons, so every caller is covered.
  if (!resultModeAvailable(mode)) return
  if (resultMode.value === 'ui' && !await confirmExitUiMode()) return
  resultMode.value = mode
  onResultModeChanged.value?.(mode)
}

/** Shows a tab's own mode on switching to it, unguarded: the switch already confirmed. */
function restoreResultMode(mode: ResultMode): boolean {
  if (resultMode.value === mode) return false
  resultMode.value = mode
  onResultModeChanged.value?.(mode)
  return true
}

/** The host's leave-input-mode prompt; false when the user cancelled. */
async function confirmExitUiMode(): Promise<boolean> {
  return await onExitUiModeRequest.value?.() ?? true
}

function getResultMode(): ResultMode {
  return resultMode.value
}

function setUiOverridesDirty(dirty: boolean): void {
  uiOverridesDirty.value = dirty
}

function onSaveUiOverrides(): void {
  onSaveUiOverridesRequest.value?.()
}

function setUiPauseState(state: UiPauseState | null): void {
  uiPause.value = state
}

function onUiPauseStep(direction: 'next' | 'previous'): void {
  onUiPauseStepRequest.value?.(direction)
}

function setPreviewLoading(groupId: string, loading: boolean): void {
  if (loading) previewLoadingGroups.value.add(groupId)
  else previewLoadingGroups.value.delete(groupId)
}

const zoomTarget = shallowRef<HTMLElement | null>(null)
const zoomText = ref('')
let zoomTimer: number

function stepZoom(levels: number[], current: number, up: boolean): number {
  return levels[levels.indexOf(current) + (up ? 1 : -1)] ?? current
}

function showZoom(target: HTMLElement, text: string): void {
  zoomTarget.value = target
  zoomText.value = text
  window.clearTimeout(zoomTimer)
  zoomTimer = window.setTimeout(() => { zoomText.value = '' }, 1200)
}

function onEditorWheel(event: WheelEvent): void {
  if (!event.deltaY) return
  event.preventDefault()
  event.stopPropagation()
  zoom.editorFontSizePt = stepZoom(EDITOR_FONT_SIZES_PT, zoom.editorFontSizePt, event.deltaY < 0)
  showZoom(event.currentTarget as HTMLElement, zoom.editorFontSizePt + ' pt')
}

watch(() => zoom.previewZoomPercent, percent => {
  for (const pair of [...previewEls.values(), ...uiPrintEls.values()]) {
    for (const frame of pair) {
      frame?.contentWindow?.postMessage({ type: 'cpdZoom', scale: percent / 100 }, '*')
    }
  }
})

function setPreviewTheme(theme: 'light' | 'dark'): void {
  previewTheme.value = theme
}

const PREVIEW_READY_TIMEOUT_MS = 30000
const frameReadyWaiters = new Map<HTMLIFrameElement, () => void>()

/**
 * Resolves on the ping injectPreviewAgent posts; the element's own load event fires for
 * the initial about:blank too. Timed out so a stuck document still reaches the screen.
 */
function awaitFrameReady(frame: HTMLIFrameElement): Promise<void> {
  frameReadyWaiters.get(frame)?.()
  return new Promise(resolve => {
    const finish = () => {
      if (frameReadyWaiters.get(frame) !== finish) return
      frameReadyWaiters.delete(frame)
      window.clearTimeout(timer)
      resolve()
    }
    const timer = window.setTimeout(finish, PREVIEW_READY_TIMEOUT_MS)
    frameReadyWaiters.set(frame, finish)
  })
}

function resolveFrameReady(source: MessageEventSource | null): void {
  for (const [frame, done] of frameReadyWaiters) {
    if (frame.contentWindow === source) {
      done()
      return
    }
  }
}

/**
 * Writes into the back buffer and brings it forward once painted. The front index is
 * set, not toggled, so racing renders cannot flip back to the stale slot.
 */
function commitToBuffer(frameId: string, html: string): Promise<void> {
  const slot: 0 | 1 = frontIndex(frameId) === 0 ? 1 : 0
  const pair = framePair(frameId)
  const frame = pair?.[slot]
  if (!frame) return Promise.resolve()
  const demoted = pair?.[frontIndex(frameId)]
  loadingBuffer.value = { ...loadingBuffer.value, [frameId]: slot }
  const ready = awaitFrameReady(frame)
  frame.srcdoc = html
  return ready.then(() => {
    frontBuffer.value = { ...frontBuffer.value, [frameId]: slot }
    // The demoted buffer is only overwritten by the next render, so a large one is
    // emptied rather than left holding a second copy.
    if (demoted && demoted !== frame && html.length > BACK_BUFFER_CLEAR_CHARS) demoted.srcdoc = ''
  })
}

// srcdoc forces a fresh browsing context; reusing one document via doc.open()/write()
// desynced WebKit's scrolling state and lost the preview's scrollbar.
// `frameHtml`, when given, is shown in place of `html`, which stays the worksheet's own render.
function setPreviewHtml(groupId: string, html: string, scrollToLine?: number, docKey = '', frameHtml?: string): Promise<void> {
  if (!previewEls.has(groupId)) return Promise.resolve()
  const isUi = resultMode.value === 'ui'
  docKeyByFrame.set(groupId, docKey)
  // An explicit line target outranks restoring the old position.
  const seed = scrollToLine === undefined ? scrollByFrameDoc.get(scrollKey(groupId, docKey)) : undefined
  let out = injectPreviewAgent(
    injectLineLinks(frameHtml ?? html, scrollToLine, groupId, undefined, !isUi),
    groupId,
    !!onClipboardReadRequest.value,
    seed,
  )
  out = injectPreviewConsole(out, groupId)
  out = injectUiPosition(out, groupId)
  if (isUi) out = injectUiHistory(out, groupId)
  previewHtmlByGroup.set(groupId, html)
  setPreviewHtmlOutput(groupId, html)
  return commitToBuffer(groupId, out)
}

/**
 * Writes the report beside the input form. No controls and no logging, so it skips the #UI
 * event script and console interception, and the line links whose editor is hidden.
 */
function setUiPrintHtml(groupId: string, html: string, docKey = ''): Promise<void> {
  if (!uiPrintEls.has(groupId)) return Promise.resolve()
  const frameId = UI_PRINT_FRAME + groupId
  docKeyByFrame.set(frameId, docKey)
  const out = injectPreviewAgent(
    injectLineLinks(html, undefined, groupId, frameId, false),
    frameId,
    !!onClipboardReadRequest.value,
    scrollByFrameDoc.get(scrollKey(frameId, docKey)),
  )
  return commitToBuffer(frameId, out)
}

function isUiPrintVisible(): boolean {
  return uiPrintVisible.value
}

function toggleUiPrint(): void {
  uiPrintVisible.value = !uiPrintVisible.value
  onUiPrintToggled.value?.(uiPrintVisible.value)
}

// Mirrors the last render's body into the 'html' channel, replacing the group's prior
// line. Clipped, since the cap counts lines and not their length.
function setPreviewHtmlOutput(groupId: string, html: string): void {
  outputLines.value = outputLines.value.filter(l => !(l.channel === 'html' && l.groupId === groupId))
  appendOutput('info', truncateForOutput(extractBodyHtml(html), MAX_HTML_MIRROR_CHARS), 'html', groupId)
}

// Editor/TOC -> preview sync, moving the report pane with it. `exact` drops the
// nearest-preceding-line fallback, so a hidden heading jumps nowhere.
function scrollPreviewToSourceLine(groupId: string, line: number, exact = false): void {
  const msg = { type: 'scrollPreviewToLine', line, exact }
  frontFrame(groupId)?.contentWindow?.postMessage(msg, '*')
  frontFrame(UI_PRINT_FRAME + groupId)?.contentWindow?.postMessage(msg, '*')
}

// Per-render line-link behaviour ported from vscode-calcpad; its CSS lives in the
// backend's template.html. `lineLinks` turns off just the hover arrows, which the input
// form and its report drop along with the editor they navigate to.
function injectLineLinks(
  html: string,
  scrollToLine: number | undefined,
  groupId: string,
  frameId: string = groupId,
  lineLinks: boolean = true,
): string {
  const scrollTarget = typeof scrollToLine === 'number' ? String(scrollToLine) : 'null'
  const gid = JSON.stringify(groupId)
  const fid = JSON.stringify(frameId)
  const body = [
    "document.addEventListener('DOMContentLoaded', function() {",
    "  var GROUP_ID = " + gid + ";",
    "  var FRAME_ID = " + fid + ";",
    "  var post = function(line, lineType) {",
    "    try { window.parent.postMessage({ type: 'navigateToLine', line: line, lineType: lineType, groupId: GROUP_ID }, '*'); } catch (e) {}",
    "  };",
    // Replaces WebKitGTK's broken native menu. pointerdown dismisses and
    // contextmenu reopens, so a right-click nets an open menu.
    "  var postMenu = function(type, e) {",
    "    var sel = ''; try { sel = String(window.getSelection() || ''); } catch (_e) {}",
    // Only this side can see what is focused; injectPreviewAgent publishes the probe.
    "    var editable = false;",
    "    try { editable = !!(window.__calcpadPreviewEditable && window.__calcpadPreviewEditable()); } catch (_e1) {}",
    "    try { window.parent.postMessage({ type: type, x: e ? e.clientX : 0, y: e ? e.clientY : 0, selection: sel, editable: editable, groupId: FRAME_ID }, '*'); } catch (_e2) {}",
    "  };",
    // Datagrids bring their own menu, so a right-click inside one is left alone.
    "  document.addEventListener('contextmenu', function(e) {",
    "    var t = e.target;",
    "    if (t && t.closest && t.closest('.jss_container, .calcpad-ui-datagrid')) return;",
    "    e.preventDefault(); postMenu('previewContextMenu', e);",
    "  });",
    "  document.addEventListener('pointerdown', function() { postMenu('previewContextMenuDismiss', null); });",
    "  document.addEventListener('keydown', function(e) {",
    "    if ((e.ctrlKey || e.metaKey) && (e.key === 'f' || e.key === 'F')) {",
    "      e.preventDefault();",
    "      try { window.parent.postMessage({ type: 'previewFindOpen', groupId: FRAME_ID }, '*'); } catch (_e) {}",
    "    }",
    // Unhandled, F5 here reloads the whole desktop webview.
    ...(props.isDesktop ? [
    "    if (e.key === 'F5' && !e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey) {",
    "      e.preventDefault();",
    "      try { window.parent.postMessage({ type: 'previewRefresh', groupId: FRAME_ID }, '*'); } catch (_e) {}",
    "    }",
    ] : []),
    "  });",
    "  var isCodeView = !!document.querySelector('.line-num');",
    "  document.querySelectorAll('a[data-text]').forEach(function(link) {",
    "    link.addEventListener('click', function(e) {",
    "      e.preventDefault();",
    "      var n = link.getAttribute('data-text');",
    "      if (!n) return;",
    "      var lineType = (link.classList.contains('line-num') || isCodeView) ? 'source' : 'output';",
    "      post(parseInt(n, 10), lineType);",
    "    });",
    "  });",
    // A sandboxed frame may navigate itself, so no activation reaches the default action.
    // Known schemes go to the host, which prompts. auxclick covers middle-click.
    "  function onLinkActivate(e) {",
    "    if (e.type === 'auxclick' && e.button !== 1) return;",
    "    var a = e.target && e.target.closest ? e.target.closest('a[href]') : null;",
    "    if (!a || a.hasAttribute('data-text')) return;",
    "    var href = a.getAttribute('href') || '';",
    "    if (!href) return;",
    "    e.preventDefault();",
    // srcdoc has no document URL: the default action blanks the frame.
    "    if (href.charAt(0) === '#') { scrollToFragment(href.slice(1)); return; }",
    "    if (!/^(https?|file):/i.test(href)) return;",
    "    try { window.parent.postMessage({ type: 'openExternal', url: href, groupId: FRAME_ID }, '*'); } catch (_e) {}",
    "  }",
    "  function scrollToFragment(raw) {",
    "    var id = raw;",
    "    try { id = decodeURIComponent(raw); } catch (_e) {}",
    "    var t = id ? (document.getElementById(id) || document.getElementsByName(id)[0]) : document.body;",
    "    if (!t) return;",
    "    if (window.__calcpadReleaseScroll) window.__calcpadReleaseScroll();",
    "    t.scrollIntoView({ block: 'start' });",
    "  }",
    "  document.addEventListener('click', onLinkActivate);",
    "  document.addEventListener('auxclick', onLinkActivate);",
    ...(lineLinks ? [
    "  function hideAllLineLinks() {",
    "    document.querySelectorAll('.lineLink').forEach(function(l) { l.style.display = 'none'; });",
    "  }",
    // The arrow sits at left:-3em inside .line, so inline ones are skipped.
    "  document.querySelectorAll('.line').forEach(function(el) {",
    "    if (el.closest('a[href]') || getComputedStyle(el).display === 'inline') return;",
    "    var id = el.id || '';",
    "    var n = id.indexOf('line-') === 0 ? id.slice(5) : '';",
    "    var src = el.getAttribute('data-source-line') || n;",
    "    if (!src) return;",
    "    var link = document.createElement('a');",
    "    link.className = 'lineLink';",
    "    link.href = '#0';",
    "    link.setAttribute('data-text', src);",
    "    link.title = 'Source line ' + src;",
    "    link.textContent = '\\u2190';",
    "    link.style.display = 'none';",
    "    link.addEventListener('click', function(e) {",
    "      e.preventDefault();",
    "      post(parseInt(src, 10), 'source');",
    "    });",
    "    el.appendChild(link);",
    "    el.addEventListener('mouseenter', function() {",
    "      hideAllLineLinks();",
    "      link.style.display = 'inline-block';",
    "    });",
    "  });",
    "  window.addEventListener('scroll', hideAllLineLinks);",
    ] : []),
    // Release the scroll agent first, or its restore pulls the user back.
    "  function goTo(target, block) {",
    "    if (!target) return;",
    '    if (window.__calcpadReleaseScroll) window.__calcpadReleaseScroll();',
    "    target.scrollIntoView({ block: block });",
    "  }",
    "  document.querySelectorAll('.roundBox').forEach(function(box) {",
    "    box.addEventListener('click', function() {",
    "      var errId = box.getAttribute('data-error');",
    "      var target = errId ? document.getElementById(errId) : null;",
    "      if (!target) {",
    "        var line = box.getAttribute('data-line');",
    "        target = line ? document.getElementById('line-' + line) : null;",
    "      }",
    "      goTo(target, 'start');",
    "    });",
    "  });",
    "  var scrollToLine = " + scrollTarget + ";",
    "  if (scrollToLine !== null) goTo(document.getElementById('line-' + scrollToLine), 'center');",
    "  var focusTimer = null;",
    "  function focusPreviewLine(line, exact) {",
    "    if (typeof line !== 'number' || isNaN(line)) return;",
    "    var target = document.querySelector('[data-source-line=\"' + line + '\"]');",
    "    if (!target) {",
    "      var anchor = document.querySelector('a.line-num[data-text=\"' + line + '\"]');",
    "      if (anchor) target = anchor.closest('.line-text') || anchor;",
    "    }",
    "    if (!target && !exact) {",
    "      var best = null, bestSrc = -1;",
    "      document.querySelectorAll('[data-source-line]').forEach(function(el) {",
    "        var s = parseInt(el.getAttribute('data-source-line'), 10);",
    "        if (!isNaN(s) && s <= line && s > bestSrc) { bestSrc = s; best = el; }",
    "      });",
    "      target = best;",
    "    }",
    "    if (!target) return;",
    "    goTo(target, 'center');",
    "    document.querySelectorAll('.cpd-line-focus').forEach(function(el) { el.classList.remove('cpd-line-focus'); });",
    "    target.classList.add('cpd-line-focus');",
    "    if (focusTimer) clearTimeout(focusTimer);",
    "    focusTimer = setTimeout(function() { target.classList.remove('cpd-line-focus'); }, 1200);",
    "  }",
    "  window.addEventListener('message', function(e) {",
    "    var d = e.data;",
    "    if (d && d.type === 'scrollPreviewToLine') focusPreviewLine(d.line, d.exact);",
    "  });",
    "});",
  ].join('\n')
  return insertHeadScript(html, body)
}

/**
 * Seeds the pre-render position for the backend's #UI script to pick up. Consumed once, and
 * in <head> so it runs before that script at </body>.
 */
function injectUiPosition(html: string, frameId: string): string {
  const state = uiPositionByFrame.get(frameId)
  if (state === undefined) return html
  uiPositionByFrame.delete(frameId)
  // The state carries a key from the document, so close any tag it could open.
  const json = JSON.stringify(state).replace(/</g, '\\u003c')
  return insertHeadScript(html, 'window.__calcpadUiPosition = ' + json + ';')
}

/** Seeds the #UI script's datagrid menu with what undo/redo can do. */
function injectUiHistory(html: string, groupId: string): string {
  const state = uiHistoryStateProvider.value?.(groupId)
  if (!state) return html
  return insertHeadScript(html, 'window.__calcpadUiHistory = ' + JSON.stringify(state) + ';')
}

function insertHeadScript(html: string, body: string): string {
  const script = '<' + 'script>' + body + '</' + 'script>'
  const headIdx = html.indexOf('<head>')
  if (headIdx >= 0) {
    return html.slice(0, headIdx + 6) + script + html.slice(headIdx + 6)
  }
  return script + html
}

/**
 * The frame's half of find-in-preview and the clipboard bridge. Done in the frame so it can
 * keep an opaque origin; from the host it would need `allow-same-origin`. `desktopHost`
 * takes Ctrl+C/X/V and the app shortcuts in the capture phase, ahead of the datagrid library.
 */
function injectPreviewAgent(
  html: string,
  frameId: string,
  desktopHost: boolean,
  scroll: PreviewScrollState | undefined,
): string {
  const id = JSON.stringify(frameId)
  const body = [
    '(function() {',
    '  var FRAME_ID = ' + id + ';',
    '  if (window.__calcpadAgentReady) return;',
    '  window.__calcpadAgentReady = true;',
    "  function setZoom(scale) { document.documentElement.style.zoom = scale; }",
    '  setZoom(' + zoom.previewZoomPercent / 100 + ');',
    "  var send = function(msg) { msg.frameId = FRAME_ID; try { window.parent.postMessage(msg, '*'); } catch (_e) {} };",
    "  window.addEventListener('wheel', function(e) {",
    '    if (!e.ctrlKey || !e.deltaY) return;',
    '    e.preventDefault();',
    '    e.stopPropagation();',
    "    send({ type: 'previewZoomWheel', up: e.deltaY < 0 });",
    '  }, { capture: true, passive: false });',
    '  var navigationDirection = ' + navigationDirection.toString() + ';',
    "  document.addEventListener('keydown', function(e) {",
    '    if (!navigationDirection(e, navigator.platform)) return;',
    '    e.preventDefault();',
    '    e.stopImmediatePropagation();',
    "    send({ type: 'previewShortcut', key: e.key, code: e.code, ctrlKey: e.ctrlKey, shiftKey: e.shiftKey, altKey: e.altKey, metaKey: e.metaKey });",
    '  }, true);',
    "  ['mousedown', 'mouseup', 'auxclick'].forEach(function(type) {",
    '    document.addEventListener(type, function(e) {',
    '      if (e.button !== 3 && e.button !== 4) return;',
    '      e.preventDefault();',
    '      e.stopImmediatePropagation();',
    "      if (type === 'mousedown') send({ type: 'previewHistoryMouse', button: e.button });",
    '    }, true);',
    '  });',
    '',
    // ---- focus probes ----
    // A datagrid keeps its position in the library, so its own inputs take the sheet path.
    '  function activeInput() {',
    '    var el = document.activeElement;',
    "    if (!el || (el.tagName !== 'INPUT' && el.tagName !== 'TEXTAREA')) return null;",
    "    if (el.closest && el.closest('.calcpad-ui-datagrid')) return null;",
    '    return el;',
    '  }',
    '  function activeSheet() {',
    '    var js = window.jspreadsheet;',
    '    var sheet = js && js.current;',
    '    return sheet && sheet.selectedCell ? sheet : null;',
    '  }',
    // Read by the context-menu post in injectLineLinks, which runs later.
    '  window.__calcpadPreviewEditable = function() {',
    '    return !!(activeInput() || activeSheet());',
    '  };',
    '',
    // ---- clipboard ----
    // A programmatic edit raises neither the 'input' nor the 'change' the #UI script
    // needs. A non-numeric edit is left uncommitted rather than reverted.
    '  var UI_NUMBER = /^[-+]?(\\d+\\.?\\d*|\\.\\d+)$/;',
    '  function commit(input) {',
    "    input.dispatchEvent(new Event('input', { bubbles: true }));",
    "    if (UI_NUMBER.test(input.value.trim())) input.dispatchEvent(new Event('change', { bubbles: true }));",
    '  }',
    '  function runClipboard(action, text) {',
    '    var input = activeInput();',
    '    if (input) {',
    '      var start = input.selectionStart || 0;',
    '      var end = input.selectionEnd == null ? start : input.selectionEnd;',
    "      if (action === 'paste') {",
    "        var t = (text || '').trim();",
    '        if (!t) return;',
    "        input.setRangeText(t, start, end, 'end');",
    '        commit(input);',
    '        return;',
    '      }',
    '      if (end === start) return;',
    "      send({ type: 'previewClipboardText', text: input.value.substring(start, end) });",
    "      if (action === 'cut') { input.setRangeText('', start, end, 'end'); commit(input); }",
    '      return;',
    '    }',
    '    var sheet = activeSheet();',
    '    if (sheet) {',
    '      var sel = sheet.selectedCell;',
    '      var x1 = Math.min(sel[0], sel[2]), x2 = Math.max(sel[0], sel[2]);',
    '      var y1 = Math.min(sel[1], sel[3]), y2 = Math.max(sel[1], sel[3]);',
    "      if (action === 'paste') { if (text) sheet.paste(x1, y1, text); return; }",
    '      var data = sheet.getData();',
    '      var rows = [];',
    "      for (var r = y1; r <= y2; r++) rows.push(data[r].slice(x1, x2 + 1).join('\\t'));",
    "      send({ type: 'previewClipboardText', text: rows.join('\\n') });",
    // Every cell is an element of a matrix literal, so a cleared one is a zero.
    "      if (action === 'cut')",
    '        for (var r2 = y1; r2 <= y2; r2++)',
    "          for (var c = x1; c <= x2; c++) sheet.setValueFromCoords(c, r2, '0');",
    '      return;',
    '    }',
    "    if (action === 'paste') return;",
    "    var selection = '';",
    "    try { selection = String(window.getSelection() || ''); } catch (_e) {}",
    "    if (selection) send({ type: 'previewClipboardText', text: selection });",
    '  }',
    "  document.addEventListener('keydown', function(e) {",
    "    if (e.key.toLowerCase() !== 'i' || !e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;",
    '    e.preventDefault();',
    '    e.stopPropagation();',
    "    send({ type: 'previewShortcut', key: e.key, altKey: true });",
    '  }, true);',
    ...(desktopHost ? [
    "  var ACTIONS = { c: 'copy', x: 'cut', v: 'paste' };",
    "  document.addEventListener('keydown', function(e) {",
    '    if ((!e.ctrlKey && !e.metaKey) || e.altKey || e.shiftKey) return;',
    "    var action = ACTIONS[(e.key || '').toLowerCase()];",
    '    if (!action) return;',
    '    e.preventDefault();',
    '    e.stopImmediatePropagation();',
    // The host resolves paste text and echoes the action back as cpdClipboardExec.
    "    send({ type: 'previewClipboardAction', action: action });",
    '  }, true);',
    '',
    // ---- app shortcuts ----
    // Ctrl+keys go to main.ts's window handler, which a frame's keys never reach; it acts
    // only on app shortcuts. Kept here: select all, find, clipboard, undo/redo.
    // AltGr reports as Ctrl+Alt, so it is skipped to keep those characters typeable.
    "  var FRAME_KEYS = 'acfvxyz';",
    "  document.addEventListener('keydown', function(e) {",
    "    if (!e.ctrlKey || e.metaKey || e.getModifierState('AltGraph')) return;",
    "    var k = (e.key || '').toLowerCase();",
    "    if (k !== 'tab' && (k.length !== 1 || FRAME_KEYS.indexOf(k) !== -1)) return;",
    '    e.preventDefault();',
    "    send({ type: 'previewShortcut', key: e.key, ctrlKey: e.ctrlKey, shiftKey: e.shiftKey, altKey: e.altKey });",
    '  }, true);',
    ] : []),
    '',
    // ---- find ----
    '  var matches = [];',
    '  var current = 0;',
    '  function clearMarks() {',
    "    var marks = document.querySelectorAll('mark.cpd-find');",
    '    for (var i = 0; i < marks.length; i++) {',
    '      var m = marks[i];',
    '      var parent = m.parentNode;',
    '      if (!parent) continue;',
    "      parent.replaceChild(document.createTextNode(m.textContent || ''), m);",
    '      parent.normalize();',
    '    }',
    '    matches = [];',
    '    current = 0;',
    '  }',
    '  function highlight() {',
    '    for (var i = 0; i < matches.length; i++) matches[i].classList.remove(\'cpd-find-current\');',
    '    var target = matches[current];',
    '    if (!target) return;',
    "    target.classList.add('cpd-find-current');",
    '    if (window.__calcpadReleaseScroll) window.__calcpadReleaseScroll();',
    "    target.scrollIntoView({ block: 'center' });",
    '  }',
    '  function applyFind(query) {',
    '    clearMarks();',
    '    if (!query || !document.body) { send({ type: \'cpdFindResult\', total: 0, current: 0 }); return; }',
    '    var needle = query.toLowerCase();',
    '    var walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT, {',
    '      acceptNode: function(node) {',
    '        var p = node.parentElement;',
    '        if (!node.nodeValue || !p) return NodeFilter.FILTER_REJECT;',
    "        if (p.tagName === 'SCRIPT' || p.tagName === 'STYLE') return NodeFilter.FILTER_REJECT;",
    '        return node.nodeValue.toLowerCase().indexOf(needle) !== -1',
    '          ? NodeFilter.FILTER_ACCEPT',
    '          : NodeFilter.FILTER_REJECT;',
    '      }',
    '    });',
    '    var targets = [];',
    '    var n = walker.nextNode();',
    '    while (n) { targets.push(n); n = walker.nextNode(); }',
    '    for (var i = 0; i < targets.length; i++) {',
    '      var node = targets[i];',
    "      var text = node.nodeValue || '';",
    '      var hay = text.toLowerCase();',
    '      var frag = document.createDocumentFragment();',
    '      var last = 0;',
    '      var idx = hay.indexOf(needle);',
    '      while (idx !== -1) {',
    '        if (idx > last) frag.appendChild(document.createTextNode(text.slice(last, idx)));',
    "        var mark = document.createElement('mark');",
    "        mark.className = 'cpd-find';",
    '        mark.textContent = text.slice(idx, idx + query.length);',
    '        frag.appendChild(mark);',
    '        matches.push(mark);',
    '        last = idx + query.length;',
    '        idx = hay.indexOf(needle, last);',
    '      }',
    '      if (last < text.length) frag.appendChild(document.createTextNode(text.slice(last)));',
    '      if (node.parentNode) node.parentNode.replaceChild(frag, node);',
    '    }',
    '    current = 0;',
    '    highlight();',
    "    send({ type: 'cpdFindResult', total: matches.length, current: current });",
    '  }',
    '  function stepFind(dir) {',
    '    if (!matches.length) return;',
    '    current = (current + dir + matches.length) % matches.length;',
    '    highlight();',
    "    send({ type: 'cpdFindResult', total: matches.length, current: current });",
    '  }',
    '',
    // ---- scroll ----
    // srcdoc replaces the document every render, so the position is handed to the host
    // and seeded back. The #UI script restores focus and caret, but not the position.
    scrollAnchorScript(
      "function(s) { send({ type: 'cpdScrollState', x: s.x, y: s.y, atEnd: s.atEnd, anchor: s.anchor }); }",
      scroll,
    ),
    '',
    // ---- readiness ----
    // Tells the host to bring this buffer forward; the iframe's own load event also fires
    // for about:blank. Held, with a cap, until the scroll agent has applied its position.
    "  window.addEventListener('load', function() {",
    "    var ready = function() { send({ type: 'cpdFrameReady' }); };",
    '    if (window.__calcpadScrollSettled) window.__calcpadScrollSettled(ready);',
    '    else ready();',
    '  });',
    '',
    // ---- command channel ----
    // Only the host embeds this document, so window.parent is the only valid sender.
    "  window.addEventListener('message', function(e) {",
    '    if (e.source !== window.parent) return;',
    '    var d = e.data;',
    "    if (!d || typeof d.type !== 'string') return;",
    "    if (d.type === 'cpdZoom') setZoom(d.scale);",
    "    else if (d.type === 'cpdFindApply') applyFind(String(d.query || ''));",
    "    else if (d.type === 'cpdFindStep') stepFind(Number(d.dir) || 0);",
    "    else if (d.type === 'cpdFindClear') clearMarks();",
    "    else if (d.type === 'cpdClipboardExec') runClipboard(d.action, d.text);",
    '  });',
    '})();',
  ].join('\n')
  return insertHeadScript(html, body)
}

// Forwards iframe console.* and uncaught errors to the host, tagged with groupId so the
// Output panel can split them by editor group.
function injectPreviewConsole(html: string, groupId: string): string {
  const maxMessages = maxPreviewConsoleMessages.value
  const gid = JSON.stringify(groupId)
  const body = [
    // Clipped and counted inside the frame, or a logging loop pushes its whole heap
    // across the boundary.
    consoleRelayGuardScript(maxMessages),
    '(function() {',
    // Before the patch guard so it is always set; the #UI script tags messages with it.
    '  window.__calcpadGroupId = ' + gid + ';',
    '  if (window.__calcpadConsolePatched) return;',
    '  window.__calcpadConsolePatched = true;',
    '  var GROUP_ID = ' + gid + ';',
    '  var post = function(level, args) {',
    '    var msg = Array.from(args).map(function(a) {',
    '      if (a instanceof Error) return a.stack || a.message;',
    "      if (typeof a === 'object') { try { return JSON.stringify(a); } catch (e) { return String(a); } }",
    '      return String(a);',
    "    }).join(' ');",
    '    var line = window.__calcpadRelayLine(msg);',
    '    if (line === null) return;',
    "    try { window.parent.postMessage({ type: 'previewConsole', level: level, message: line, groupId: GROUP_ID }, '*'); } catch (e) {}",
    '  };',
    "  ['log','info','debug','warn','error'].forEach(function(level) {",
    '    var orig = console[level];',
    '    console[level] = function() { try { orig.apply(console, arguments); } catch (e) {} post(level, arguments); };',
    '  });',
    "  window.addEventListener('error', function(e) {",
    "    post('error', ['[Uncaught] ' + (e.message || '') + ' (' + (e.filename || '') + ':' + (e.lineno || 0) + ':' + (e.colno || 0) + ')']);",
    '  });',
    "  window.addEventListener('unhandledrejection', function(e) {",
    '    var r = e.reason; var d = r && (r.stack || r.message) || String(r);',
    "    post('error', ['[Unhandled Rejection] ' + d]);",
    '  });',
    // CSP violations and resource load failures: a refused fetch never throws, and a
    // resource error does not bubble to the window listener.
    previewDiagnosticsScript('function(level, message) { post(level, [message]); }', maxMessages),
    "  console.log('CalcpadCE preview console interception initialized');",
    '})();',
  ].join('\n')
  const open = '<' + 'script>'
  const close = '</' + 'script>'
  const script = open + body + close
  const headIdx = html.indexOf('<head>')
  if (headIdx >= 0) {
    return html.slice(0, headIdx + 6) + script + html.slice(headIdx + 6)
  }
  return script + html
}

function setProblems(groupId: string, markers: ProblemItem[]): void {
  const g = groups.value.find(g => g.id === groupId)
  if (!g) return
  g.problems = markers
  g.errorCount = markers.filter(m => m.severity === 8).length
  g.warningCount = markers.filter(m => m.severity === 4).length
  g.infoCount = markers.filter(m => m.severity === 2).length
}

onMounted(async () => {
  document.addEventListener('mousedown', onDocumentInteractionForTabMenu)
  document.addEventListener('keydown', onDocumentInteractionForTabMenu)
  window.addEventListener('message', onPreviewWindowMessage)
  if (props.isDesktop) {
    unlistenFileDrag = await getCurrentWindow().onDragDropEvent(({ payload }) => {
      if (payload.type === 'enter') {
        draggedFileNames.value = payload.paths.filter(path => /\.cpdz?$/i.test(path)).map(pathBasename)
      } else if (payload.type === 'drop' || payload.type === 'leave') {
        draggedFileNames.value = []
      }
    })
  }
})

onBeforeUnmount(() => {
  window.clearTimeout(zoomTimer)
  document.removeEventListener('mousedown', onDocumentInteractionForTabMenu)
  document.removeEventListener('keydown', onDocumentInteractionForTabMenu)
  window.removeEventListener('message', onPreviewWindowMessage)
  unlistenFileDrag?.()
})

// ---- In-app confirm dialog ----
export type ConfirmChoice = 'yes' | 'no' | 'cancel'

interface ConfirmState {
  title: string
  message: string
  yesLabel: string
  noLabel: string
  resolve: (c: ConfirmChoice) => void
}

const confirmState = ref<ConfirmState | null>(null)

function showConfirm(opts: {
  title: string
  message: string
  yesLabel?: string
  noLabel?: string
}): Promise<ConfirmChoice> {
  // A prompt still up answers cancel.
  confirmState.value?.resolve('cancel')
  return new Promise(resolve => {
    confirmState.value = {
      title: opts.title,
      message: opts.message,
      yesLabel: opts.yesLabel ?? 'Yes',
      noLabel: opts.noLabel ?? 'No',
      resolve,
    }
  })
}

function resolveConfirm(choice: ConfirmChoice): void {
  const state = confirmState.value
  if (!state) return
  confirmState.value = null
  state.resolve(choice)
}

// ---- External-link prompt ----
interface OpenLinkState {
  url: string
  mode: 'browser' | 'file'
  resolve: (ok: boolean) => void
}

const openLinkState = ref<OpenLinkState | null>(null)

function showOpenLink(url: string, mode: OpenLinkState['mode'] = 'browser'): Promise<boolean> {
  openLinkState.value?.resolve(false)
  return new Promise(resolve => {
    openLinkState.value = { url, mode, resolve }
  })
}

function resolveOpenLink(ok: boolean): void {
  const state = openLinkState.value
  if (!state) return
  openLinkState.value = null
  state.resolve(ok)
}

// ---- External-change conflict prompt ----
interface FileConflictState {
  title: string
  filePath: string
  mine: string
  theirs: string
  resolve: (choice: FileConflictChoice | null) => void
}

const fileConflictState = ref<FileConflictState | null>(null)

/** Resolves null when dismissed without a choice. */
function showFileConflict(opts: Omit<FileConflictState, 'resolve'>): Promise<FileConflictChoice | null> {
  fileConflictState.value?.resolve(null)
  return new Promise(resolve => {
    fileConflictState.value = { ...opts, resolve }
  })
}

function resolveFileConflict(choice: FileConflictChoice | null): void {
  const state = fileConflictState.value
  if (!state) return
  fileConflictState.value = null
  state.resolve(choice)
}

// ---- In-app quick-pick dialog ----
interface QuickPickOptionUi {
  label: string
  detail?: string
}

interface QuickPickState {
  title: string
  placeholder?: string
  options: QuickPickOptionUi[]
  resolve: (index: number | null) => void
}

const quickPickState = ref<QuickPickState | null>(null)

/** Show a single-select list; resolves with the chosen option index, or null if dismissed. */
function showQuickPick(opts: {
  title: string
  placeholder?: string
  options: QuickPickOptionUi[]
}): Promise<number | null> {
  // A prompt still up counts as dismissed.
  quickPickState.value?.resolve(null)
  return new Promise(resolve => {
    quickPickState.value = {
      title: opts.title,
      placeholder: opts.placeholder,
      options: opts.options,
      resolve,
    }
  })
}

function resolveQuickPick(index: number | null): void {
  const state = quickPickState.value
  if (!state) return
  quickPickState.value = null
  state.resolve(index)
}

defineExpose({
  setAutoRunEnabled,
  setWindowTitle,
  onCommandRequest,
  // group lifecycle
  addGroup,
  removeGroup,
  setActiveGroup,
  groupIds,
  getEditorContainer,
  onSplitRequest,
  onCloseGroupRequest,
  onGroupFocusRequest,
  onRunRequest,
  // panels / preview
  toggleSidebar,
  showSidebar,
  togglePreview,
  onLayoutChanged,
  setLayout,
  isPreviewVisible,
  setPreviewHtml,
  setPreviewLoading,
  setServerStatus,
  setPreviewTheme,
  scrollPreviewToSourceLine,
  isPreviewFrameSource,
  setProblems,
  onGotoProblem,
  onPreviewToggled,
  onResultModeChanged,
  setResultMode,
  restoreResultMode,
  getResultMode,
  resultModeAvailable,
  setUiOverridesDirty,
  onSaveUiOverridesRequest,
  onExitUiModeRequest,
  setUiPauseState,
  onUiPauseStepRequest,
  uiHistoryStateProvider,
  setUiPrintHtml,
  isUiPrintVisible,
  onUiPrintToggled,
  appendOutput,
  clearOutput,
  showOutput,
  setMaxOutputLines,
  setMaxPreviewConsoleMessages,
  showConfirm,
  showOpenLink,
  showQuickPick,
  showFileConflict,
  // tabs
  setTabs,
  onTabActivate,
  onTabCloseRequest,
  onNewTabRequest,
  onTabCloseOthersRequest,
  onTabCloseAllRequest,
  onTabOpenContainingFolderRequest,
  onTabCopyFullPathRequest,
  onTabCopyRelativePathRequest,
  onCopyTextRequest,
  onClipboardReadRequest,
  runFocusedPreviewClipboardAction,
  openFindInFocusedPreview,
  onOpenFullHtmlRequest,
})
</script>
