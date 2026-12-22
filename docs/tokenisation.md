---
layout: doc
title: Tokenisation
description: Use the codeintelligence.file.tokens capability, understand token kinds, ranges, pagination and the non-allocating tokeniser design.
permalink: /tokenisation/
---

# Tokenisation

The plugin exposes tokenisation as the tagged capability `codeintelligence.file.tokens`. The model discovers it through tags and capability search rather than seeing another standalone MCP tool.

## Capability metadata

| Field | Value |
|---|---|
| Capability id | `codeintelligence.file.tokens` |
| Category | `codeintelligence` |
| Tags | `file.read`, `file.parse`, `tokens` |
| Inputs | `file` |
| Outputs | `tokens` |
| Permissions | `FileSystemRead` |

Example discovery:

```json
{
  "tags": ["file.parse"]
}
```

Example execution arguments:

```json
{
  "path": "src/Program.cs",
  "start": 0,
  "end": 512,
  "offset": 0,
  "limit": 100
}
```

| Argument | Type | Description |
|---|---|---|
| `path` | string, required | Project-relative path or absolute path inside the project root. |
| `start` | integer, optional | Inclusive character offset where tokenisation starts. Defaults to `0`. |
| `end` | integer, optional | Exclusive character offset where tokenisation ends. Defaults to end of file. |
| `offset` | integer, optional | Zero-based token index to start returning from. Defaults to `0`. |
| `limit` | integer, optional | Maximum tokens to return. Defaults to `500`, clamped to `1..2000`. |

The response includes the file length, resolved range, total token count, returned count, `hasMore`, and tokens:

```json
{
  "path": "src/Program.cs",
  "fileLength": 512,
  "range": { "start": 0, "end": 512 },
  "offset": 0,
  "limit": 100,
  "totalTokens": 42,
  "returnedTokens": 42,
  "hasMore": false,
  "tokens": [
    {
      "kind": "KeywordClass",
      "start": 0,
      "end": 5,
      "text": "class"
    }
  ]
}
```

Returned token offsets are **absolute file offsets**, even when only a sub-range was requested. The model can use a token's `start`/`end` as the next request's `start`/`end` to narrow a follow-up call.

## Token kinds

`TokenKind` is a byte-backed enum shared by the SDK and tokeniser.

Core kinds:

- `Identifier`, `Keyword`
- `Number`, `String`, `Character`
- `LineComment`, `BlockComment`, `DocumentationComment`
- `Punctuation`, `Operator`

Keyword kinds cover common language constructs across languages, including declaration, modifier, control-flow, OOP and type keywords. Plugins register exact keywords to these kinds through `ISyntaxRegistration.When`.

## Syntax rules

Tokenisation is driven by rules registered through `ISyntaxContributor` / `ISyntaxRegistration`:

- **Keywords** map exact case-sensitive words to token kinds.
- **String types** register single-character delimiters; backtick-delimited strings may span lines.
- **Custom string readers** handle prefixes such as `$"` and verbatim `@"..."` strings, including raw/multiline or custom escape rules through a delegate.
- **Comments** support line prefixes and block open/close pairs. Built-in C-style comments and documentation comments are always available.

Rules compile into an immutable syntax snapshot. Prefix rules are sorted longest-first so more specific prefixes win, and keywords are matched with a span-based dictionary alternate lookup.

## Non-allocating design

The tokeniser is designed to stay allocation-free on the hot path:

- Source is scanned directly as a `ReadOnlySpan<char>`.
- `TokenizerContext` is a stack-only `ref struct` with no heap escape.
- Registered syntax rules live in an immutable snapshot published copy-on-write during registration.
- Keyword lookup uses the dictionary alternate lookup over `ReadOnlySpan<char>`, avoiding string slicing.
- `Token` is an 8-byte readonly struct: byte-backed `TokenKind`, 16-bit `Length` and 32-bit `Start`.
- Tokens longer than `ushort.MaxValue` characters are split into sequential chunks instead of truncating their length.
- The tokeniser and its registry are internal; plugins only interact through the SDK contracts.

## Validation responses

Capability failures are structured and use stable error codes:

| Situation | Error code |
|---|---|
| Missing or invalid argument types, invalid range/offset | `invalid_arguments` |
| Path resolves outside the project root | `path_outside_project` |
| Missing or unsupported file path | `invalid_path` |
| File does not exist | `file_not_found` |

For development visibility into these responses, run `scripts/runner.zsh` and use `probe` or `invoke`. See [Development & Testing]({{ '/development/' | relative_url }}).
