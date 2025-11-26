# Auto Code Clean & Format On Save

[![Build status](https://ci.appveyor.com/api/projects/status/bh50nba9a5o8y5sf?svg=true)](https://ci.appveyor.com/project/madskristensen/AutoCodeCleanupFormatOnSave)

Automatically runs Visual Studio **Code Cleanup** profiles on save and provides context-menu commands to clean/format entire scopes (file, project, solution). Optionally removes comments using selectable modes.

Download the extension at the  
[Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=MadsKristensen.AutoCodeCleanupFormatOnSave)  
or try the  
[CI build](http://vsixgallery.com/extension/0f6404b0-e96d-4305-8f30-6705d143757d/).

---------------------------------------

## What it does

Visual Studio **Code Cleanup** automatically formats code and applies your coding style preferences.  
This extension adds:

1. **Run Code Cleanup on Save**
   - Automatically executes **Profile 1** or **Profile 2** when saving supported files.

2. **Cleanup & Format from context menus**
   - Right-click a **Solution** → *Cleanup and Format* (runs for all projects/files).
   - Right-click a **Project** → *Cleanup and Format* (runs for selected projects).
   - Right-click one or more **files** → *Cleanup and Format*.

3. **Remove comments with modes**
   - From any supported right-click scope (**file, project, solution**) you can choose:
     - **None**
     - **Line (//)**
     - **Block (/* */)**
     - **XML Doc (///)**
     - **All**
   - The chosen mode is stored in options and used on save / cleanup.

4. **Status Bar progress**
   - During large cleanups, the Status Bar shows progress and current file name.
   - Also shows the selected comment mode after changing it.

5. **Cancel running cleanup**
   - If a cleanup is running, clicking the same *Cleanup and Format* command again cancels it.

6. **Auto cleanup after comment mode change (optional behavior)**
   - When Code Cleanup on save is enabled, changing comment mode triggers a one-time cleanup for the current selection.

---

## Supported files

Cleanup and comment removal run on:

- `.cs`
- `.vb`
- `.fs`

Comment removal is applied only for C# (`.cs`) files.

---

## Configure Code Cleanup profiles

At the bottom of the editor, click **Configure Code Cleanup…**

![Code Cleanup Menu](art/code-cleanup-menu.png)

By default, **Profile 1** is executed on save by this extension.  
You can switch to **Profile 2** in options.

---

## Options

The options page lets you control:

- Enable/disable cleanup on save
- Choose which profile to run automatically
- Select **Comment Removal Mode**

![Options](art/options.png)

---

## Cleanup & Format from right-click menus

### Solution
Right-click a solution node:

- **Cleanup and Format**
- **Remove Comments** → choose your mode

### Project
Right-click a project node:

- **Cleanup and Format**
- **Remove Comments** → choose your mode

### File / Item
Right-click one or multiple items:

- **Cleanup and Format**
- **Remove Comments** → choose your mode

---

## Remove comments

Comment removal runs **after** Code Cleanup.

Modes:

- **None**: no comment removal
- **Line (//)**: removes single-line comments
- **Block (/* */)**: removes block comments
- **XML Doc (///)**: removes documentation comments
- **All**: removes all comment types

---

## Notes for large solutions

- Cleanup uses Status Bar progress to avoid “silent long runs”.
- Files opened by the cleanup process are closed afterwards if they weren’t initially open.
- You can cancel anytime by re-clicking the same cleanup command.

---

## License

[Apache 2.0](LICENSE)
