---
description: 'Markdown documentation and agent customization standards for eklee-home-maintenance'
applyTo: '**/*.md'
---

## Markdown Content Rules

- Write repository documentation, not blog posts. Do not require publishing metadata, featured images, or a nonexistent categories file.
- Use clear headings with consecutive levels. When frontmatter supplies `title`, start the body at H2; otherwise use one H1 when appropriate.
- Separate headings, paragraphs, lists, and fenced code blocks with blank lines.
- Use fenced code blocks with a language identifier, including `text` for plain output.
- Prefer ASCII punctuation and remove trailing whitespace.
- Keep documentation aligned with confirmed requirements and actual implementation; identify proposals and deferred features explicitly.

## Formatting and Structure

- Use `-` for unordered lists and consistent numbered lists. Keep nesting shallow.
- Use descriptive Markdown links and relative paths for files in this repository. Verify that referenced files and commands exist before presenting them as available.
- Include alt text for images and use tables only when they improve scanning.
- Wrap prose where practical, keeping lines under 400 characters without breaking URLs or commands.
- Keep guidance concise and actionable; avoid duplicate instructions or invented architecture.

## Frontmatter

- Include `title` and `description` for repository documentation.
- Include `description` and matching `applyTo` globs for instruction files.
- Use the appropriate VS Code frontmatter for agents, prompts, and skills; do not add blog metadata to customization files.
- Quote YAML values containing colons or other ambiguous syntax and preserve the frontmatter delimiters.

## Validation

- Use repository Markdown and frontmatter validators when configured. Do not claim they exist before checking.
- Otherwise check frontmatter, heading structure, fenced code, local links, and whitespace directly.
- Exclude fenced code when validating headings; code comments are not Markdown headings.
- Report documentation checks separately from application builds or tests.