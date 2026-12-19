import * as monaco from 'monaco-editor';

/**
 * Monaco leaves its global hover factory bound to a disposed diff editor's services, so every
 * later context menu throws. A throwaway top-level editor rebinds it to the root services.
 */
export function disposeDiffEditor(diffEditor: monaco.editor.IStandaloneDiffEditor): void {
    diffEditor.dispose();
    monaco.editor.create(document.createElement('div'), { model: null }).dispose();
}
