using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;

namespace AutoCodeCleanupFormatOnSave
{
    internal static class InvisibleCleanupRunner
    {
        public static bool TryOpenInvisible(
            string filePath,
            out ITextBuffer buffer,
            out IVsInvisibleEditor invisibleEditor)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            buffer = null;
            invisibleEditor = null;

            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return false;
            }

            var invisibleEditorMgr =
                ServiceProvider.GlobalProvider.GetService(typeof(SVsInvisibleEditorManager)) as IVsInvisibleEditorManager;

            if (invisibleEditorMgr == null)
            {
                return false;
            }

            int hr = invisibleEditorMgr.RegisterInvisibleEditor(
                filePath,
                null,
                (uint)_EDITORREGFLAGS.RIEF_ENABLECACHING,
                null,
                out invisibleEditor);

            if (ErrorHandler.Failed(hr) || invisibleEditor == null)
            {
                return false;
            }

            IntPtr docDataPtr;
            hr = invisibleEditor.GetDocData(
                fEnsureWritable: 1,
                riid: typeof(IVsTextLines).GUID,
                ppDocData: out docDataPtr);

            if (ErrorHandler.Failed(hr) || docDataPtr == IntPtr.Zero)
            {
                CloseInvisible(invisibleEditor);
                invisibleEditor = null;
                return false;
            }

            object docDataObj = null;
            try
            {
                docDataObj = Marshal.GetObjectForIUnknown(docDataPtr);
            }
            catch
            {
                CloseInvisible(invisibleEditor);
                invisibleEditor = null;
                return false;
            }

            var lines = docDataObj as IVsTextLines;
            if (lines == null)
            {
                CloseInvisible(invisibleEditor);
                invisibleEditor = null;
                return false;
            }

            var componentModel =
                ServiceProvider.GlobalProvider.GetService(typeof(SComponentModel)) as IComponentModel;

            if (componentModel == null)
            {
                CloseInvisible(invisibleEditor);
                invisibleEditor = null;
                return false;
            }

            var adapterFactory = componentModel.GetService<IVsEditorAdaptersFactoryService>();
            if (adapterFactory == null)
            {
                CloseInvisible(invisibleEditor);
                invisibleEditor = null;
                return false;
            }

            buffer = adapterFactory.GetDocumentBuffer(lines);
            return buffer != null;
        }

        public static void CloseInvisible(IVsInvisibleEditor editor)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (editor == null)
            {
                return;
            }

            try
            {
                Marshal.FinalReleaseComObject(editor);
            }
            catch
            {
            }
        }

        public static void RunCleanupOnBuffer(ITextBuffer buffer)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var componentModel =
                ServiceProvider.GlobalProvider.GetService(typeof(SComponentModel)) as IComponentModel;

            if (componentModel == null)
            {
                return;
            }

            var textFactory = componentModel.GetService<ITextEditorFactoryService>();
            if (textFactory == null)
            {
                return;
            }

            ITextView view = null;
            try
            {
                view = textFactory.CreateTextView(buffer);

                CleanupRunner.RunForView(view, buffer);
            }
            finally
            {
                var disp = view as IDisposable;
                if (disp != null)
                {
                    disp.Dispose();
                }
            }
        }
    }
}
