---
description: "C# file organization rules for top-level classes and interfaces"
applyTo: '**/*.cs'
---

# C# File Organization

## Rules

* Put each user-authored top-level `class` or `interface` that is new or materially refactored in its own file named `<DeclarationName>.cs`.
* Treat a declaration as materially refactored when it is renamed, moved, split, or its top-level responsibility or public surface changes substantially.
* Do not require restructuring for private implementation-only edits in an existing multi-declaration file.
* Do not require migration of existing files that contain multiple top-level declarations unless the requested work materially refactors those declarations.
* Exclude nested types, including private helper types, and generated files such as files under `bin/` or `obj/` and `*.g.cs`, `*.designer.cs`, or `*.generated.cs` files.
* Preserve `Program.cs` top-level statements and its `public partial class Program;` test-accessibility marker together in the entry-point file.
* Do not apply this policy to `record`, `struct`, `enum`, or `delegate` declarations.