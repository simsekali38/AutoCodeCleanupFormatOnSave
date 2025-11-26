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

        public const int RemoveCommentsMenu = 0x0300;
        public const int RemoveCommentsMenuGroup = 0x0301;

        public const int RemoveCommentsNone = 0x0310;
        public const int RemoveCommentsLine = 0x0311;
        public const int RemoveCommentsBlock = 0x0312;
        public const int RemoveCommentsXml = 0x0313;
        public const int RemoveCommentsAll = 0x0314;

        public const int RemoveCommentsMenuSolution = 0x0320;
        public const int RemoveCommentsMenuGroupSolution = 0x0321;

        public const int RemoveCommentsNoneSolution = 0x0322;
        public const int RemoveCommentsLineSolution = 0x0323;
        public const int RemoveCommentsBlockSolution = 0x0324;
        public const int RemoveCommentsXmlSolution = 0x0325;
        public const int RemoveCommentsAllSolution = 0x0326;

        public const int RemoveCommentsMenuProject = 0x0330;
        public const int RemoveCommentsMenuGroupProject = 0x0331;

        public const int RemoveCommentsNoneProject = 0x0332;
        public const int RemoveCommentsLineProject = 0x0333;
        public const int RemoveCommentsBlockProject = 0x0334;
        public const int RemoveCommentsXmlProject = 0x0335;
        public const int RemoveCommentsAllProject = 0x0336;
    }
}
