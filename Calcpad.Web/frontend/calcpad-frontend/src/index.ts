// =============================================================================
// calcpad-frontend — Shared CalcPad frontend logic
// =============================================================================

// --- Types -------------------------------------------------------------------
export type {
    LintRequest,
    LintResponse,
    LintDiagnostic,
    LintRelatedLocation,
    HighlightRequest,
    HighlightResponse,
    HighlightToken,
    DefinitionsRequest,
    DefinitionsResponse,
    ParseModeRange,
    MacroDefinition,
    FunctionDefinition,
    VariableDefinition,
    VariableTypeChange,
    CustomUnitDefinition,
    SymbolLocation,
    SymbolKind,
    SymbolAtPositionRequest,
    SymbolAtPositionResponse,
    PrettifyRequest,
    PrettifyResponse,
    CalcpadError,
    CalcpadErrorRange,
    CalcpadFunctionFrame,
    CalcpadErrorSource,
    ConvertResult,
    UiConvertOptions,
    UiPauseState,
    ExportVariant,
    CpdzDecodeResponse,
    CpdzEncodeResponse,
    PortableBundleResult,
    PortablePackageResult,
} from './types/api';
export { CalcpadTokenType, CalcpadTypeId } from './types/api';

export type { ILogger, IFileSystem } from './types/interfaces';
export type {
    S3Result, S3UploadRequest, S3UploadResponse, S3UploadReply, S3ObjectInfo, S3Change,
    S3Checkout, S3ServerVersion,
} from './types/s3';
export { isS3WorkingCopy, normalizeS3Url, uploadS3Image, uploadToS3 } from './services/s3';
export type { S3UploadTarget } from './services/s3';
export { runS3Action, s3Translator, s3Time, s3KeyPath } from './services/s3-checkouts';
export type {
    S3CheckoutHost, S3EditorDoc, S3Conflict, S3ResolveChoice, S3Action, S3ActionResult, S3Target,
} from './services/s3-checkouts';
export { createS3ChangeList } from './services/s3-changes';
export { s3ErrorText } from './services/s3-errors';
export type { S3Refresh } from './services/s3-changes';

export type { SettingOption, MetadataSettingKey } from './types/catalog';
export { specForKey, validateCatalogValue } from './types/catalog';

export type { PdfSettings } from './types/pdf-settings';
export {
    DEFAULT_PDF_SETTINGS,
    resolveStoredPdfSettings,
    resolveEffectivePdfSettings,
    PDF_SETTING_KEYS,
    pdfSpec,
    validatePdfValue,
} from './types/pdf-settings';

export type { CalcpadSettings, CalcpadExtras, CalcpadSettingsBlob, WriteMode, CalcpadLogLevel } from './types/settings';
export {
    WRITE_MODE_OPTIONS,
    coerceWriteMode,
    LOG_LEVEL_OPTIONS,
    coerceLogLevel,
    writesAllowed,
    getDefaultSettings,
    getDefaultExtras,
    getDefaultSettingsBlob,
    deserializeSettingsBlob,
    serializeSettingsBlob,
    getExtraString,
    getExtraBool,
    getExtraNumber,
    getExtraObject,
    colorScaleToEnum,
    lightDirectionToEnum,
    buildApiSettings,
    METADATA_SETTINGS_KEYS,
    settingSpec,
    validateSettingValue,
    SETTINGS_PATH,
    DEFAULT_CALCPAD_SETTINGS,
} from './types/settings';

export type {
    SnippetParameterDto,
    SnippetDto,
    SnippetsResponse,
    InsertItem,
    InsertDataTree,
    SnippetsLoadedCallback,
} from './types/snippets';

// --- API Client --------------------------------------------------------------
export { CalcpadApiClient, API_TOKEN_HEADER, parseConvertErrorHeader, parseConvertPauseHeader, combineSignals } from './api/client';
export {
    BROWSER_NOT_FOUND,
    BrowserNotFoundError,
    isBrowserNotFound,
    BROWSER_LAUNCH_FAILED,
    BrowserLaunchFailedError,
    isBrowserLaunchFailed,
    pdfResponseError,
    fetchPdfBrowserStatus,
    installPdfBrowser,
} from './api/pdf-browser';
export type { PdfBrowserStatus } from './api/pdf-browser';

// --- Services ----------------------------------------------------------------
export { CalcpadLintService } from './services/linter';
export { IncludedLintStore, includePathKey } from './services/included-lint';
export type { IncludedLintDiagnostic } from './services/included-lint';
export { expandRunErrors } from './services/run-errors';
export type { RunErrorMark, RunErrorLink } from './services/run-errors';
export { CalcpadDefinitionsService } from './services/definitions';
export { CalcpadSnippetService } from './services/snippets';
export { setLogLevel, getLogLevel, shouldLog, DISPLAY_LOG_LEVEL, toDisplayLogLevel } from './services/log-level';
export type { DisplayLogLevel } from './services/log-level';
export { ConnectionMonitor } from './services/connection-monitor';
export type {
    ServerStatus,
    ServerLifecycleState,
    ConnectionMonitorOptions,
} from './services/connection-monitor';
export {
    SEMANTIC_TOKEN_TYPES,
    TOKEN_TYPE_MAP,
    mapTokenTypeToIndex,
    SEMANTIC_TOKEN_MODIFIERS,
    getTokenModifiers,
} from './services/highlight';

// --- Base64 Truncation -------------------------------------------------------
export { truncateBase64Content } from './services/base64-truncate';

// --- Image Utilities ---------------------------------------------------------
export {
    IMAGE_EXTENSIONS,
    IMAGE_MIME_TYPES,
    mimeFromExtension,
    isImageExtension,
    buildImageCommentLine,
    bytesToBase64,
} from './services/image-utils';
export type { ImageStorageMode, PickedImage } from './services/image-utils';

// --- HTML Body Extraction ------------------------------------------------------
export { extractBodyHtml } from './services/html-body';
export { previewDiagnosticsScript } from './services/preview-diagnostics';

// --- Preview Memory Limits ---------------------------------------------------
export {
    DEFAULT_PREVIEW_SIZE_MB,
    MIN_PREVIEW_SIZE_MB,
    MAX_PREVIEW_SIZE_MB,
    MAX_INLINE_IMAGE_TOTAL_BYTES,
    MAX_HTML_MIRROR_CHARS,
    BACK_BUFFER_CLEAR_CHARS,
    DEFAULT_CONSOLE_MESSAGES_PER_DOCUMENT,
    MIN_CONSOLE_MESSAGES_PER_DOCUMENT,
    MAX_CONSOLE_MESSAGES_PER_DOCUMENT,
    MAX_CONSOLE_MESSAGE_CHARS,
    consoleMessageLimit,
    previewSizeLimitChars,
    formatSize,
    truncateForOutput,
    previewLimitNoticeHtml,
    consoleRelayGuardScript,
} from './services/preview-limits';
export type { PreviewLimitNotice } from './services/preview-limits';
export {
    CUSTOMIZATION_KEYS, CUSTOM_SNIPPETS_CATEGORY, QUICK_TYPE_MAX_LENGTH, DEFAULT_KEYBINDINGS, DEFAULT_QUICK_TYPES,
    readCustomizations, customizationExtras, snippetKey, newCustomSnippetId, applySnippetCustomizations,
    quickTypesFor, buildQuickTypeMap, removeQuickType, validateQuickType, customSnippetFromDefinition, snippetDraftForSymbol, snippetDraftAt, snippetDraftFromText,
    CUSTOM_SNIPPET_TYPES, sanitizeCustomSnippet,
} from './services/customizations';
export type { CustomSnippet, UserCustomizations, SnippetLike, QuickTypeError, DefinitionKind, DefinitionLike, CustomSnippetType } from './services/customizations';
export {
    hotkeyFromEvent, normalizeHotkey, formatHotkey, toVSCodeKey, toPortableHotkey, validateHotkey, reservedHotkeys, isMacPlatform,
} from './services/hotkeys';
export type { HotkeyBinding } from './services/hotkeys';
export {
    KEYBINDING_COMMANDS, SETTING_KEYBINDING_PREFIX, RUN_SETTING_HOTKEY_COMMAND, keybindingCommand, defaultKeybinding,
    buildHotkeyMap, hotkeyMapFromSetting, findKeybindingConflict,
} from './services/keybindings';
export type { KeybindingCommand, KeybindingConflict } from './services/keybindings';
export { SETTING_TOGGLES, isToggleSetting, buildSettingToggle } from './services/setting-actions';
export type { SettingToggleContext, SettingToggleResult } from './services/setting-actions';

export type { ScrollAnchor, PreviewScrollState } from './services/scroll-anchor';
export { scrollAnchorScript, parseScrollState } from './services/scroll-anchor';

// --- Print Preview -------------------------------------------------------------
export { pdfViewerHtml, pdfPreviewErrorHtml } from './services/pdf-viewer';
export type { PdfViewerOptions } from './services/pdf-viewer';

// --- Plot Extraction + ZIP ---------------------------------------------------
export { extractPlotsFromHtml } from './services/plot-extract';
export type { ExtractedPlot } from './services/plot-extract';
export { buildZip } from './services/zip-writer';
export type { ZipEntry } from './services/zip-writer';
export { UiOverrideStore, readUiOverrides, writeUiOverrides, extractUiControls, classifyUiOverrides, selectionLineRange, rowInRange } from './services/ui-overrides';
export { computeUiOverrideHints, shiftUiControls, uiOverrideHintTitle, UiOverrideHintTracker } from './services/ui-override-hints';
export {
    parseUiLine, applyUiValue, isSourceUiControl, effectiveUiOverrideKey, uiOverrideKeysFor,
    planUiOverridesToSource, planUiValueToSource, uiControlsWithEditedValues,
} from './services/ui-source-sync';
export type { UiAssignment, UiLine, UiSourcePlan } from './services/ui-source-sync';
export { UiPauseStore, hasPauseSteps } from './services/ui-pause';
export { UiEditHistory } from './services/ui-history';
export {
    FILE_INFO_KEY, FILE_INFO_FIELDS, findFileInfoBlock, readFileInfo, sanitizeFileInfoPatch,
    planFileInfoEdit, writeFileInfo, stampFileInfo, planFileInfoStamp, fileStem,
    stampFileInfoText, patchFileInfoText, fillFileInfo, savedSinceReview, onlyReviewChanged, pdfDocumentTitle, isSaveAsCopy, adoptFileInfo, takesFileInfo,
} from './services/file-info';
export type { FileInfo, FileInfoStamp } from './services/file-info';
export {
    UI_OVERRIDES_KEY, METADATA_ANCHOR, METADATA_HIDDEN_TEXT, findMetadataFooter, findMetadataFooterSpan, findMetadataHiddenSpan, findStrayUiOverrides, planMetadataFooter,
    applyLineEdits, toRangeEdits, keepSelectionOutOfSpan,
} from './services/metadata-footer';
export type { LineEdit, RangeEdit, MetadataFooter, FooterChanges, LinePosition } from './services/metadata-footer';
export {
    isCompiledPath,
    inlineImageSources,
    ImageBudgetError,
    MAX_COMPILED_IMAGE_TOTAL_BYTES,
    COMPILED_EXTENSION,
    COMPILED_MIME,
} from './services/cpdz';
export type { InlineImageBudget } from './services/cpdz';
export {
    pathDirname,
    pathBasename,
    pathRelative,
    pathIsAbsolute,
    pathResolve,
    pathExtension,
} from './services/paths';
export type { UiOverrides, UiValueChange, UiControl, UiOverrideRow, LineRange } from './services/ui-overrides';
export type { UiOverrideHint, UiOverrideHintLabels, SourceEdit, UiOverrideHintTrackerOptions } from './services/ui-override-hints';
export type { UiHistoryState } from './services/ui-history';

// --- Message Bridge (base class) --------------------------------------------
export { BaseMessageBridge, variantRender } from './services/message-bridge/base';
export type { ExportRequest, VariantRender, DraftForm } from './services/message-bridge/base';

// --- Headings / TOC ----------------------------------------------------------
export type { TocHeading } from './services/headings';
export { parseHeadings } from './services/headings';

export {
    decodeExitCode,
    SERVER_CONFIG_ERROR_EXIT_CODE,
    extractConfigError,
    formatCrashReportPayload,
    buildCrashRecord,
} from './services/crash-report';
export type { CrashRecordInput } from './services/crash-report';

// --- Text Analysis -----------------------------------------------------------
export {
    OPERATOR_REPLACEMENTS,
    isOperatorTriggerChar,
    isInsideStringOrComment,
    findOperatorReplacement,
} from './text/operators';
export {
    findQuickTypeReplacement,
} from './text/quick-type';
export {
    buildInsertSnippet,
    hasSnippetPlaceholders,
    replaceParameterPlaceholders,
    formatInsertLabel,
} from './text/snippet-insert';
export type { CompletionKind, CompletionData } from './text/completion-format';
export {
    completionRangeStart,
    buildParameterSnippet,
    buildParameterizedDoc,
    formatMacroCompletion,
    formatFunctionCompletion,
    formatVariableCompletion,
    getVariableTypeAt,
    formatBuiltinSnippetCompletion,
    isCompletableBuiltin,
    completableSnippets,
    builtinSortText,
    FAVORITE_COMPLETION_MARK,
} from './text/completion-format';
export {
    INDENT_INCREASE_PATTERNS,
    INDENT_DECREASE_PATTERNS,
    shouldIncreaseIndent,
    shouldDecreaseIndent,
    getIndentation,
    couldCompleteDedentKeyword,
    calculateExpectedIndent,
} from './text/auto-indent';
export type { InlineFormat, CommentFormat, ParseMode } from './text/comment-formatting';
export {
    HTML_INLINE,
    MARKDOWN_INLINE,
    getIndentLength,
    splitIndent,
    stripCommentPrefix,
    stripCpdSnippetWrapper,
    lineHasCommentPrefix,
    isColumnInTextContext,
    getCommentPrefixInsertColumn,
    buildHeadingLine,
    buildParagraphLine,
    buildListLines,
    getParseModeAt,
    isHtmlCommentLine,
    wrapHtmlComment,
    unwrapHtmlComment,
} from './text/comment-formatting';
export type {
    MetadataCommentData,
    MetadataCommentBlock,
    MetadataLayout,
    MetadataLayoutSegment,
    MetadataLineContext,
    MetadataDefKind,
    MetadataDefinition,
    DefinitionResolver,
    LintCode,
    SettingsValues,
    SettingsDirective,
    PdfCommentValues,
} from './text/metadata-comment';
export {
    PARAM_TYPES,
    LINT_CODES,
    findMetadataCommentBlock,
    computeMetadataBlock,
    serializeMetadataComment,
    hasMetadataContent,
    settingsDirectiveOnLine,
    serializeSettingsDirective,
    pdfSettingsFromDocument,
    analyzeMetadataLine,
} from './text/metadata-comment';
export type { SourceDefinition } from './text/source-definitions';
export { scanSourceDefinitions, buildSourceDefinitionResolver } from './text/source-definitions';
export type {
    UiDirectiveData,
    UiDirectiveBlock,
    UiPropertyKey,
} from './text/ui-directive';
export {
    UI_PROPERTY_KEYS,
    findUiDirectiveBlock,
    serializeUiDirective,
    documentHasUiDirectives,
} from './text/ui-directive';
export type {
    PathRootKind,
    PathRootDeclaration,
    DeclaredPathRoots,
    ResolvedPathRoots,
} from './text/path-roots';
export {
    hasPathRootToken,
    getPathRootTokenKind,
    isUserToken,
    isS3Token,
    expandUserToken,
    parsePathRootDeclaration,
    scanDeclaredPathRoots,
    resolvePathRoot,
    resolveDeclaredPathRoots,
    expandPathRootToken,
    createReferenceResolver,
} from './text/path-roots';
export type {
    Directive,
    DirectiveParse,
    CompletionPathRootsParams,
    PathRootTokenOption,
} from './text/directives';
export {
    parseDirectiveLine,
    INCLUDE_EXTENSIONS,
    DATA_EXTENSIONS,
    extensionsForDirective,
    PATH_ROOT_TOKEN,
    PATH_ROOT_LABEL,
    USER_TOKEN,
    DIRECTIVE_TRIGGER_CHARACTERS,
    resolveCompletionPathRoots,
    pathRootTokenOptions,
    hasDanglingCloseBrace,
} from './text/directives';
