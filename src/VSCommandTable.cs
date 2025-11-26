using System;

namespace AutoCodeCleanupFormatOnSave
{
    internal sealed partial class PackageGuids
    {
        public const string GuidAutoCodeCleanupFormatOnSavePackageString = "aee4d337-3c9a-4f9b-86ae-6dd7bd751bd5";
        public const string GuidValidFileString = "e53facf8-0840-4d99-bd57-fafcb7de25e4";
        public const string GuidAutoCodeCleanupFormatOnSavePackageCmdSetString = "d8b9208d-7e71-4fbe-9c53-6950c7c5679b";
        public const string GuidEditorCommandsString = "160961b3-909d-4b28-9353-a1bef587b4a6";

        public static readonly Guid GuidAutoCodeCleanupFormatOnSavePackage = new Guid(GuidAutoCodeCleanupFormatOnSavePackageString);
        public static readonly Guid GuidValidFile = new Guid(GuidValidFileString);
        public static readonly Guid GuidAutoCodeCleanupFormatOnSavePackageCmdSet = new Guid(GuidAutoCodeCleanupFormatOnSavePackageCmdSetString);
        public static readonly Guid GuidEditorCommands = new Guid(GuidEditorCommandsString);
    }

    internal sealed partial class PackageIds
    {
        public const int RunOnSave = 0x0100;
        public const int IdgCtxCodeCleanupProfiles = 0x0025;

        public const int MySolutionGroup = 0x1020;
        public const int MyProjectGroup = 0x1021;

        public const int CleanupAndFormatSolution = 0x0200;
        public const int CleanupAndFormatProject = 0x0201;

        public const int MyItemGroup = 0x1022;
        public const int CleanupAndFormatFile = 0x0202;
    }
}
