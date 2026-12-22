#!/usr/bin/env zsh
# Interactive and self-test MCP runner for the code intelligence plugin.
#
# Spawns `aio-mcp --this` from the plugin repository root and talks to it over
# newline-delimited JSON-RPC exactly like an MCP client / LLM would.
#
# Usage:
#   scripts/runner.zsh                 # interactive session
#   scripts/runner.zsh --test          # scripted behavioural checks (used by unit tests)
#   scripts/runner.zsh --raw           # print full MCP tool results in interactive mode
#
# Environment:
#   AIO_MCP   CLI command to launch (default: aio-mcp). May include arguments,
#             e.g. "dotnet /path/to/AIO.Core.dll".

emulate -L zsh
setopt no_beep

SCRIPT_DIR="${0:A:h}"
REPO_ROOT="${SCRIPT_DIR:h}"
CAPABILITY_ID="codeintelligence.file.tokens"
FIXTURE_SOURCE=$'// line comment function class\n/// documentation comment function\nclass Foo\n{\n    /* block comment class */\n    function bar() { var count = 42; return "class"; }\n}'

RUN_TEST=0
RAW_OUTPUT=0
HOME_DIR=""
KEEP_HOME=0
NEXT_ID=1
COPROC_PID=""
STDERR_FILE=""
FIXTURE_FILE=""
TEST_ERROR=""
PASS_COUNT=0
FAIL_COUNT=0
MANIFEST_PATH=""
PLUGIN_ID=""
MANIFEST_CONTRIBUTIONS="{}"
CATALOG_CAPABILITIES="[]"
CATALOG_TOOLS="[]"
CATALOG_FILE_TYPES="[]"
PROBE_DIR=""

print_help() {
    cat <<'EOF'
Plugin visibility commands (only this plugin's contributions):
  actions / list               List this plugin's capabilities, tools, file types, categories
  info                         Show this plugin's manifest/lifecycle detail
  schema <id>                  Full metadata and input schema for an action or category
  invoke <id> [json-args]      Invoke any plugin action (capability, tool, file handler)
  invoke-all [json-args]       Invoke every action discovered for this plugin
  probe [capability-id]        Run all response scenarios for the capability (default: file tokens)
  refresh                      Rebuild the plugin action catalog

LLM/MCP discovery commands:
  tools                        List MCP tools (tools/list)
  search <query>               search_capabilities with a text query
  tags list                    List all tags advertised by this plugin (with counts/actions)
  tags find <text>             Search this plugin's tags by text
  tags <tag> [<tag> ...]       search_capabilities with tags (narrowing)
  capability <id>              get_capability for full metadata/schema
  call <id> [json-args]        Alias for invoke
  skills <query>               search_skills with a query
  categories <query>           search_task_categories with a query
  file-types <query>           search_file_types with a query
  plugin <plugin-id>           get_plugin_information for one plugin
  raw <json>                   Send a raw JSON-RPC request object, e.g. {"method":"tools/list"}
  help                         Show this help
  quit / exit                  Close the session

You can also paste any JSON object line to send it as a raw JSON-RPC request.
EOF
}

cleanup() {
    if [[ -n "$COPROC_PID" ]]; then
        kill -TERM "$COPROC_PID" 2>/dev/null || true
        local i
        for i in {1..10}; do
            kill -0 "$COPROC_PID" 2>/dev/null || break
            sleep 0.1
        done
        kill -KILL "$COPROC_PID" 2>/dev/null || true
        wait "$COPROC_PID" 2>/dev/null || true
        COPROC_PID=""
    fi
    [[ -n "$FIXTURE_FILE" ]] && rm -f -- "$FIXTURE_FILE"
    [[ -n "$PROBE_DIR" ]] && rm -rf -- "$PROBE_DIR"
    [[ -n "$STDERR_FILE" ]] && rm -f -- "$STDERR_FILE"
    if [[ -n "$HOME_DIR" ]]; then
        if (( KEEP_HOME )); then
            print -r -- "Kept AIO home: $HOME_DIR"
        else
            rm -rf -- "$HOME_DIR"
        fi
    fi
}
trap cleanup EXIT INT TERM

die() {
    print -u2 -- "$*"
    exit 1
}

start_session() {
    local -a aio_cmd
    aio_cmd=(${=AIO_MCP:-aio-mcp})
    (( ${#aio_cmd} > 0 )) || die "AIO_MCP is empty."

    if [[ -z "$HOME_DIR" ]]; then
        HOME_DIR="$(mktemp -d "${TMPDIR:-/tmp}/aio-mcp-runner-home.XXXXXX")" || die "Failed to create temporary home."
    fi
    STDERR_FILE="$(mktemp "${TMPDIR:-/tmp}/aio-mcp-runner-stderr.XXXXXX")" || die "Failed to create stderr file."

    coproc "${aio_cmd[@]}" --this --home "$HOME_DIR" --project "$REPO_ROOT" 2>"$STDERR_FILE"
    COPROC_PID=$!
    [[ -n "$COPROC_PID" ]] || die "Failed to start aio-mcp."

    local init_result
    init_result="$(mcp_request "initialize" '{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"aio-runner","version":"1.0.0"}}')" || die "MCP initialization failed."
    mcp_notify "notifications/initialized"
    refresh_catalog || die "Failed to build the plugin action catalog."
}

mcp_notify() {
    local method="$1"
    local params="${2:-}"
    local payload
    if [[ -n "$params" ]]; then
        payload="$(jq -cn --arg method "$method" --argjson params "$params" '{jsonrpc:"2.0",method:$method,params:$params}')" || return 1
    else
        payload="$(jq -cn --arg method "$method" '{jsonrpc:"2.0",method:$method}')" || return 1
    fi
    print -p -- "$payload"
}

mcp_request() {
    local method="$1"
    local params="${2:-{\}}"
    local id=$(( NEXT_ID++ ))
    local payload
    payload="$(jq -cn --argjson id "$id" --arg method "$method" --argjson params "$params" '{jsonrpc:"2.0",id:$id,method:$method,params:$params}')" || return 1
    print -p -- "$payload"

    local line response_id
    while IFS= read -r -p line; do
        [[ -z "$line" ]] && continue
        response_id="$(print -r -- "$line" | jq -r '.id // empty' 2>/dev/null)" || continue
        if [[ "$response_id" == "$id" ]]; then
            if print -r -- "$line" | jq -e 'has("error")' >/dev/null 2>&1; then
                print -u2 -- "MCP error: $(print -r -- "$line" | jq -c '.error')"
                return 1
            fi
            print -r -- "$line" | jq -c '.result'
            return 0
        fi
    done

    print -u2 -- "aio-mcp exited before responding to $method."
    if [[ -n "$STDERR_FILE" && -f "$STDERR_FILE" ]]; then
        cat -- "$STDERR_FILE" >&2
    fi
    return 1
}

mcp_call_tool() {
    local name="$1"
    local arguments="${2:-{\}}"
    local params
    params="$(jq -cn --arg name "$name" --argjson arguments "$arguments" '{name:$name,arguments:$arguments}')" || return 1
    mcp_request "tools/call" "$params"
}

print_tool_result() {
    local result="$1"
    if (( RAW_OUTPUT )); then
        print -r -- "$result" | jq .
        return
    fi

    local structured
    structured="$(print -r -- "$result" | jq -c '.structuredContent // empty')"
    if [[ -n "$structured" ]]; then
        print -r -- "$structured" | jq .
    else
        local text
        text="$(print -r -- "$result" | jq -r '.content[0].text // empty')"
        if [[ -n "$text" ]]; then
            print -r -- "$text" | jq . 2>/dev/null || print -r -- "$text"
        else
            print -r -- "$result" | jq .
        fi
    fi
    if [[ "$(print -r -- "$result" | jq -r '.isError // false')" == "true" ]]; then
        print -r -- "isError: true"
    fi
}

trim() {
    local value="$1"
    value="${value#"${value%%[![:space:]]*}"}"
    value="${value%"${value##*[![:space:]]}"}"
    REPLY="$value"
}

handle_raw_request() {
    local payload="$1"
    local method params
    method="$(print -r -- "$payload" | jq -r '.method // empty' 2>/dev/null)"
    if [[ -z "$method" ]]; then
        print -r -- "error: raw request must be a JSON object with a 'method'"
        return 1
    fi
    params="$(print -r -- "$payload" | jq -c '.params // {}')"
    local result
    result="$(mcp_request "$method" "$params")" || return 1
    print_tool_result "$result"
}

do_call() {
    local capability_id="$1"
    local arguments="${2:-{\}}"
    local payload
    payload="$(jq -cn --arg capability_id "$capability_id" --argjson arguments "$arguments" '{capability_id:$capability_id,arguments:$arguments}')" || return 1
    local result
    result="$(mcp_call_tool "execute_capability" "$payload")" || return 1
    print_tool_result "$result"
}

load_plugin_manifest() {
    MANIFEST_PATH="$REPO_ROOT/aio.plugin.json"
    if [[ ! -f "$MANIFEST_PATH" ]]; then
        MANIFEST_PATH="$(find "$REPO_ROOT" -name aio.plugin.json -not -path '*/bin/*' -not -path '*/obj/*' -print -quit 2>/dev/null)"
    fi
    [[ -n "$MANIFEST_PATH" && -f "$MANIFEST_PATH" ]] || die "Could not find aio.plugin.json in $REPO_ROOT."
    PLUGIN_ID="$(jq -r '.id // empty' "$MANIFEST_PATH")" || die "Failed to read plugin id from $MANIFEST_PATH."
    [[ -n "$PLUGIN_ID" ]] || die "Plugin manifest $MANIFEST_PATH has no id."
    MANIFEST_CONTRIBUTIONS="$(jq -c '.contributions // {}' "$MANIFEST_PATH")" || die "Failed to read manifest contributions."
}

fetch_plugin_capabilities() {
    local offset=0 limit=25 all="[]" result payload page count truncated
    while true; do
        local args
        args="$(jq -cn --arg id "$PLUGIN_ID" --argjson offset "$offset" --argjson limit "$limit" \
            '{plugin_id:$id,include_unavailable:true,offset:$offset,limit:$limit}')" || return 1
        result="$(mcp_call_tool "search_capabilities" "$args")" || return 1
        payload="$(print -r -- "$result" | jq -c '.structuredContent')" || return 1
        page="$(print -r -- "$payload" | jq -c '.capabilities // []')" || return 1
        all="$(jq -cn --argjson a "$all" --argjson p "$page" '$a + $p')" || return 1
        count="$(print -r -- "$page" | jq 'length')" || return 1
        truncated="$(print -r -- "$payload" | jq -r '.truncated // false')" || return 1
        [[ "$truncated" != "true" || "$count" -eq 0 ]] && break
        offset=$(( offset + count ))
    done
    print -r -- "$all"
}

fetch_plugin_file_types() {
    local offset=0 limit=25 all="[]" result payload page count truncated
    while true; do
        local args
        args="$(jq -cn --arg id "$PLUGIN_ID" --argjson offset "$offset" --argjson limit "$limit" \
            '{plugin_id:$id,offset:$offset,limit:$limit}')" || return 1
        result="$(mcp_call_tool "search_file_types" "$args")" || return 1
        payload="$(print -r -- "$result" | jq -c '.structuredContent')" || return 1
        page="$(print -r -- "$payload" | jq -c '.fileTypes // []')" || return 1
        all="$(jq -cn --argjson a "$all" --argjson p "$page" '$a + $p')" || return 1
        count="$(print -r -- "$page" | jq 'length')" || return 1
        truncated="$(print -r -- "$payload" | jq -r '.truncated // false')" || return 1
        [[ "$truncated" != "true" || "$count" -eq 0 ]] && break
        offset=$(( offset + count ))
    done
    print -r -- "$all"
}

fetch_plugin_tools() {
    local response names
    response="$(mcp_request "tools/list" "{}")" || return 1
    names="$(print -r -- "$MANIFEST_CONTRIBUTIONS" | jq -c '.tools // []')" || return 1
    print -r -- "$response" | jq -c --argjson names "$names" \
        '[.tools[] | select(.name as $n | ($names | index($n)) != null)]'
}

refresh_catalog() {
    CATALOG_CAPABILITIES="$(fetch_plugin_capabilities)" || return 1
    CATALOG_TOOLS="$(fetch_plugin_tools)" || return 1
    CATALOG_FILE_TYPES="$(fetch_plugin_file_types)" || return 1
}

plugin_tag_index() {
    print -r -- "$CATALOG_CAPABILITIES" | jq -c '
        [ .[] | . as $cap | (.tags // [])[] | {tag: ., action: $cap.id} ]
        | group_by(.tag)
        | map({tag: .[0].tag, count: length, actions: (map(.action) | unique)})
        | sort_by(.tag)
    '
}

print_catalog() {
    local tags
    tags="$(plugin_tag_index)" || return 1
    jq -n \
        --arg pluginId "$PLUGIN_ID" \
        --argjson capabilities "$CATALOG_CAPABILITIES" \
        --argjson tools "$CATALOG_TOOLS" \
        --argjson fileTypes "$CATALOG_FILE_TYPES" \
        --argjson contributions "$MANIFEST_CONTRIBUTIONS" \
        --argjson tags "$tags" \
        '{
          pluginId: $pluginId,
          categories: ($contributions.categories // []),
          tags: $tags,
          capabilities: ($capabilities | map({id, name, tags, available, description: (.description | .[0:160])})),
          tools: ($tools | map({name, title, description: (.description | .[0:160])})),
          fileTypes: ($fileTypes | map({id, name, extensions, handlerCount}))
        }'
}

is_capability() {
    print -r -- "$CATALOG_CAPABILITIES" | jq -e --arg id "$1" 'any(.[]; .id == $id)' >/dev/null 2>&1
}

is_tool() {
    print -r -- "$CATALOG_TOOLS" | jq -e --arg id "$1" 'any(.[]; .name == $id)' >/dev/null 2>&1
}

is_category() {
    print -r -- "$MANIFEST_CONTRIBUTIONS" | jq -e --arg id "$1" '(.categories // []) | index($id) != null' >/dev/null 2>&1
}

is_file_type() {
    print -r -- "$CATALOG_FILE_TYPES" | jq -e --arg id "$1" 'any(.[]; .id == $id)' >/dev/null 2>&1
}

is_file_handler() {
    print -r -- "$MANIFEST_CONTRIBUTIONS" | jq -e --arg id "$1" '(.fileHandlers // []) | index($id) != null' >/dev/null 2>&1
}

describe_action() {
    local id="$1" result
    if is_capability "$id"; then
        payload="$(jq -cn --arg id "$id" '{capability_id:$id}')" || return 1
        result="$(mcp_call_tool "get_capability" "$payload")" || return 1
        print_tool_result "$result"
        return 0
    fi
    if is_tool "$id"; then
        print -r -- "$CATALOG_TOOLS" | jq --arg id "$id" '.[] | select(.name == $id)'
        return 0
    fi
    if is_file_type "$id"; then
        print -r -- "$CATALOG_FILE_TYPES" | jq --arg id "$id" '.[] | select(.id == $id)'
        return 0
    fi
    if is_file_handler "$id"; then
        print -r -- "$MANIFEST_CONTRIBUTIONS" | jq --arg id "$id" '{fileHandler: $id}'
        return 0
    fi
    if is_category "$id"; then
        payload="$(jq -cn --arg id "$id" '{category_id:$id}')" || return 1
        result="$(mcp_call_tool "get_task_category" "$payload")" || return 1
        print_tool_result "$result"
        return 0
    fi
    print -u2 -- "Unknown action '$id' for plugin $PLUGIN_ID. Run 'actions' to see the catalog."
    return 1
}

invoke_action() {
    local id="$1" args="${2:-{\}}" payload result
    if ! print -r -- "$args" | jq -e 'type == "object"' >/dev/null 2>&1; then
        print -u2 -- "error: invoke arguments must be a JSON object"
        return 1
    fi
    if is_capability "$id"; then
        payload="$(jq -cn --arg id "$id" --argjson arguments "$args" '{capability_id:$id,arguments:$arguments}')" || return 1
        result="$(mcp_call_tool "execute_capability" "$payload")" || return 1
        print_tool_result "$result"
        return 0
    fi
    if is_tool "$id"; then
        result="$(mcp_call_tool "$id" "$args")" || return 1
        print_tool_result "$result"
        return 0
    fi
    if is_file_handler "$id"; then
        payload="$(jq -cn --arg id "$id" --argjson arguments "$args" '$arguments + {handler_id:$id}')" || return 1
        result="$(mcp_call_tool "execute_file_handler" "$payload")" || return 1
        print_tool_result "$result"
        return 0
    fi
    print -u2 -- "Unknown invoke target '$id' for plugin $PLUGIN_ID. Run 'actions' to see the catalog."
    return 1
}

invoke_all_actions() {
    local args="${1:-{\}}" id count=0
    while IFS= read -r id; do
        [[ -z "$id" ]] && continue
        print -r -- "=== capability: $id ==="
        invoke_action "$id" "$args" || true
        (( count++ ))
    done < <(print -r -- "$CATALOG_CAPABILITIES" | jq -r '.[].id')

    while IFS= read -r id; do
        [[ -z "$id" ]] && continue
        print -r -- "=== tool: $id ==="
        invoke_action "$id" "$args" || true
        (( count++ ))
    done < <(print -r -- "$CATALOG_TOOLS" | jq -r '.[].name')

    while IFS= read -r id; do
        [[ -z "$id" ]] && continue
        print -r -- "=== file handler: $id ==="
        invoke_action "$id" "$args" || true
        (( count++ ))
    done < <(print -r -- "$MANIFEST_CONTRIBUTIONS" | jq -r '.fileHandlers[]?')

    print -r -- "Invoked $count plugin action(s)."
}

probe_capability() {
    local capability_id="${1:-$CAPABILITY_ID}"
    if [[ "$capability_id" != "$CAPABILITY_ID" ]]; then
        print -r -- "=== invoke $capability_id with {} ==="
        invoke_action "$capability_id" "{}" || true
        return 0
    fi

    [[ -z "$PROBE_DIR" ]] && PROBE_DIR="$(mktemp -d "$REPO_ROOT/.runner-probe.XXXXXX")" || return 1
    local relative_dir="${PROBE_DIR#$REPO_ROOT/}"
    local sample_rel="$relative_dir/sample.cs"
    local empty_rel="$relative_dir/empty.cs"
    print -n -r -- "$FIXTURE_SOURCE" > "$PROBE_DIR/sample.cs"
    : > "$PROBE_DIR/empty.cs"

    local full_result full_output start end
    print -r -- "=== probe: full_tokenisation ==="
    print -r -- "arguments: {\"path\":\"$sample_rel\"}"
    full_result="$(invoke_capability_raw "$capability_id" "$(jq -cn --arg path "$sample_rel" '{path:$path}')")" || return 1
    print_tool_result "$full_result"
    full_output="$(print -r -- "$full_result" | jq -c '.structuredContent.output')"
    start="$(print -r -- "$full_output" | jq -r '.tokens[2].start')"
    end="$(print -r -- "$full_output" | jq -r '.tokens[5].end')"

    probe_case "$capability_id" "range_slice" "$(jq -cn --arg path "$sample_rel" --argjson start "$start" --argjson end "$end" '{path:$path,start:$start,end:$end}')"
    probe_case "$capability_id" "range_pagination" "$(jq -cn --arg path "$sample_rel" --argjson start "$start" --argjson end "$end" '{path:$path,start:$start,end:$end,offset:1,limit:2}')"
    probe_case "$capability_id" "limit_clamped" "$(jq -cn --arg path "$sample_rel" '{path:$path,offset:0,limit:999999}')"
    probe_case "$capability_id" "empty_file" "$(jq -cn --arg path "$empty_rel" '{path:$path}')"
    probe_case "$capability_id" "empty_range" "$(jq -cn --arg path "$empty_rel" '{path:$path,start:0,end:0}')"
    probe_case "$capability_id" "missing_path" '{}'
    probe_case "$capability_id" "missing_file" "$(jq -cn --arg path "$sample_rel.missing" '{path:$path}')"
    probe_case "$capability_id" "outside_project" '{"path":"../outside.cs"}'
    probe_case "$capability_id" "invalid_start_type" "$(jq -cn --arg path "$sample_rel" '{path:$path,start:"not-an-int"}')"
    probe_case "$capability_id" "invalid_range" "$(jq -cn --arg path "$sample_rel" '{path:$path,start:10,end:5}')"
    probe_case "$capability_id" "negative_offset" "$(jq -cn --arg path "$sample_rel" '{path:$path,offset:-1}')"
}

invoke_capability_raw() {
    local capability_id="$1" arguments="$2" payload
    payload="$(jq -cn --arg id "$capability_id" --argjson arguments "$arguments" '{capability_id:$id,arguments:$arguments}')" || return 1
    mcp_call_tool "execute_capability" "$payload"
}

probe_case() {
    local capability_id="$1" name="$2" arguments="$3"
    print -r -- "=== probe: $name ==="
    print -r -- "arguments: $arguments"
    local result
    result="$(invoke_capability_raw "$capability_id" "$arguments")" || { print -r -- "request failed"; return 1; }
    print -r -- "$result" | jq -c '.structuredContent | {success, status, errorCode, error, isError: (.success == false)}'
    print_tool_result "$result"
}

interactive_loop() {
    print -r -- "Connected via aio-mcp --this (plugin: $PLUGIN_ID, root: $REPO_ROOT)"
    print -r -- "Type 'actions' to inspect this plugin, 'help' for commands, 'quit' to exit."
    print

    local line command rest
    local result response id raw_args args cap_id plugin_id tag_index term
    local -a tag_list
    while true; do
        if [[ -t 0 ]]; then
            print -n -- "aio> "
            IFS= read -r line || { print; break; }
        else
            IFS= read -r line || break
        fi
        trim "$line"
        line="$REPLY"
        [[ -z "$line" ]] && continue
        [[ "$line" == "quit" || "$line" == "exit" ]] && break
        if [[ "$line" == "help" ]]; then
            print_help
            continue
        fi
        if [[ "$line" == \{* ]]; then
            handle_raw_request "$line" || true
            continue
        fi

        command="${line%% *}"
        rest="${line#"$command"}"
        trim "$rest"
        rest="$REPLY"

        case "$command" in
            actions|list)
                print_catalog
                ;;
            refresh)
                refresh_catalog || continue
                print_catalog
                ;;
            info)
                result="$(mcp_call_tool "get_plugin_information" "$(jq -cn --arg id "$PLUGIN_ID" '{plugin_id:$id}')")" || continue
                print_tool_result "$result"
                ;;
            schema|describe)
                if [[ -z "$rest" ]]; then
                    print -r -- "Usage: schema <action-id>"
                    continue
                fi
                describe_action "${rest%% *}" || true
                ;;
            invoke|call|run)
                if [[ -z "$rest" ]]; then
                    print -r -- "Usage: invoke <action-id> [json-arguments]"
                    continue
                fi
                id="${rest%% *}"
                raw_args="${rest#"${rest%% *}"}"
                trim "$raw_args"
                raw_args="$REPLY"
                [[ -z "$raw_args" ]] && raw_args="{}"
                invoke_action "$id" "$raw_args" || true
                ;;
            invoke-all|all)
                raw_args="${rest:-{\}}"
                invoke_all_actions "$raw_args" || true
                ;;
            probe)
                id="${rest%% *}"
                probe_capability "$id" || true
                ;;
            tools)
                response="$(mcp_request "tools/list" "{}")" || continue
                print -r -- "$response" | jq '[.tools[] | {name, description}]'
                ;;
            search)
                if [[ -z "$rest" ]]; then
                    print -r -- "Usage: search <query>"
                    continue
                fi
                args="$(jq -cn --arg query "$rest" '{query:$query}')"
                result="$(mcp_call_tool "search_capabilities" "$args")" || continue
                print_tool_result "$result"
                ;;
            tags)
                if [[ -z "$rest" || "$rest" == "list" ]]; then
                    tag_index="$(plugin_tag_index)" || continue
                    jq -n --arg pluginId "$PLUGIN_ID" --argjson tags "$tag_index" '{pluginId:$pluginId,tags:$tags}' | jq .
                    continue
                fi
                if [[ "$rest" == "find "* || "$rest" == "search "* ]]; then
                    term="${rest#* }"
                    tag_index="$(plugin_tag_index)" || continue
                    jq -n --arg pluginId "$PLUGIN_ID" --arg term "$term" --argjson tags "$tag_index" \
                        '{pluginId:$pluginId,query:$term,tags:[$tags[] | select(.tag | ascii_downcase | contains($term | ascii_downcase))]}' | jq .
                    continue
                fi
                tag_list=(${=rest})
                args="$(print -r -- "${tag_list[@]}" | jq -R . | jq -cs '{tags:.}')" || continue
                result="$(mcp_call_tool "search_capabilities" "$args")" || continue
                print_tool_result "$result"
                ;;
            capability)
                if [[ -z "$rest" ]]; then
                    print -r -- "Usage: capability <capability-id>"
                    continue
                fi
                cap_id="${rest%% *}"
                args="$(jq -cn --arg id "$cap_id" '{capability_id:$id}')"
                result="$(mcp_call_tool "get_capability" "$args")" || continue
                print_tool_result "$result"
                ;;
            skills)
                args="$(jq -cn --arg query "$rest" 'if ($query | length) > 0 then {query:$query} else {} end')"
                result="$(mcp_call_tool "search_skills" "$args")" || continue
                print_tool_result "$result"
                ;;
            categories)
                args="$(jq -cn --arg query "$rest" 'if ($query | length) > 0 then {query:$query} else {} end')"
                result="$(mcp_call_tool "search_task_categories" "$args")" || continue
                print_tool_result "$result"
                ;;
            file-types)
                args="$(jq -cn --arg query "$rest" 'if ($query | length) > 0 then {query:$query} else {} end')"
                result="$(mcp_call_tool "search_file_types" "$args")" || continue
                print_tool_result "$result"
                ;;
            plugin)
                if [[ -z "$rest" ]]; then
                    print -r -- "Usage: plugin <plugin-id>"
                    continue
                fi
                plugin_id="${rest%% *}"
                args="$(jq -cn --arg id "$plugin_id" '{plugin_id:$id}')"
                result="$(mcp_call_tool "get_plugin_information" "$args")" || continue
                print_tool_result "$result"
                ;;
            raw)
                if [[ -z "$rest" ]]; then
                    print -r -- "Usage: raw <json-request>"
                    continue
                fi
                handle_raw_request "$rest" || true
                ;;
            *)
                print -r -- "Unknown command '$command'. Type 'help' for commands."
                ;;
        esac
    done
}

fail_test() {
    TEST_ERROR="$*"
    return 1
}

assert_eq() {
    local actual="$1" expected="$2" message="${3:-value mismatch}"
    [[ "$actual" == "$expected" ]] || fail_test "$message: expected '$expected', got '$actual'"
}

assert_jq() {
    local json="$1" filter="$2" message="$3"
    shift 3
    if ! print -r -- "$json" | jq -e "$@" "$filter" >/dev/null 2>&1; then
        fail_test "$message (jq filter: $filter)"
    fi
}

create_fixture() {
    FIXTURE_FILE="$REPO_ROOT/.runner-fixture-$$-$RANDOM.cs"
    print -n -r -- "$FIXTURE_SOURCE" > "$FIXTURE_FILE" || { fail_test "failed to create fixture"; return 1; }
    REPLY="${FIXTURE_FILE:t}"
}

remove_fixture() {
    [[ -n "$FIXTURE_FILE" ]] && rm -f -- "$FIXTURE_FILE"
    FIXTURE_FILE=""
}

check() {
    local name="$1" fn="$2"
    TEST_ERROR=""
    if "$fn"; then
        print -r -- "PASS $name"
        (( PASS_COUNT++ ))
    else
        print -r -- "FAIL $name: ${TEST_ERROR:-assertion failed}"
        (( FAIL_COUNT++ ))
    fi
}

test_tools_list_is_compact() {
    local response
    response="$(mcp_request "tools/list" "{}")" || { fail_test "tools/list failed"; return 1; }
    assert_jq "$response" '.tools | map(.name) | index("search_capabilities") != null' "search_capabilities missing" || return 1
    assert_jq "$response" '.tools | map(.name) | index("read_file_tokens") == null' "plugin tool leaked into tools/list" || return 1
    assert_jq "$response" '.tools | map(.name) | index("codeintelligence.file.tokens") == null' "capability leaked into tools/list" || return 1
}

test_unfiltered_discovery_is_rejected() {
    local tool result payload
    for tool in search_capabilities search_skills search_task_categories search_file_types; do
        result="$(mcp_call_tool "$tool" "{}")" || { fail_test "$tool call failed"; return 1; }
        assert_jq "$result" '.isError == true' "$tool should fail error" || return 1
        assert_jq "$result" '.structuredContent.error == "narrowing_required"' "$tool should require narrowing" || return 1
    done

    result="$(mcp_call_tool "get_plugin_information" "{}")" || { fail_test "get_plugin_information call failed"; return 1; }
    assert_jq "$result" '.isError == true' "get_plugin_information should require id" || return 1
    assert_jq "$result" '.structuredContent.error == "invalid_arguments"' "get_plugin_information error code" || return 1
}

test_tag_narrowing_finds_capability() {
    local result
    result="$(mcp_call_tool "search_capabilities" '{"tags":["file.parse"]}')" || { fail_test "tag search failed"; return 1; }
    assert_jq "$result" '.isError != true' "tag search should succeed" || return 1
    assert_jq "$result" '.structuredContent.total == 1' "expected one capability" || return 1
    assert_jq "$result" '.structuredContent.capabilities[0].id == "codeintelligence.file.tokens"' "wrong capability id" || return 1
    assert_jq "$result" '(.structuredContent.capabilities[0].tags | index("file.read") != null) and (.structuredContent.capabilities[0].tags | index("file.parse") != null) and (.structuredContent.capabilities[0].tags | index("tokens") != null)' "missing tags" || return 1

    result="$(mcp_call_tool "search_capabilities" '{"tags":["no.such.tag"]}')" || { fail_test "missing tag search failed"; return 1; }
    assert_jq "$result" '.isError != true' "missing tag search should succeed" || return 1
    assert_jq "$result" '.structuredContent.total == 0 and (.structuredContent.capabilities | length) == 0' "non-matching tag should return empty" || return 1

    result="$(mcp_call_tool "search_task_categories" '{"tags":["file.parse"]}')" || { fail_test "category tag search failed"; return 1; }
    assert_jq "$result" '.isError != true' "category tag search should succeed" || return 1
    assert_jq "$result" '.structuredContent.categories | map(.id) | index("codeintelligence") != null' "category not found by tag" || return 1
}

test_capability_metadata_is_taggable_and_schemaed() {
    local result
    result="$(mcp_call_tool "get_capability" '{"capability_id":"codeintelligence.file.tokens"}')" || { fail_test "get_capability failed"; return 1; }
    assert_jq "$result" '.isError != true' "get_capability should succeed" || return 1
    assert_jq "$result" '.structuredContent.capability.id == "codeintelligence.file.tokens"' "wrong capability" || return 1
    assert_jq "$result" '.structuredContent.capability.tags == ["file.read","file.parse","tokens"]' "wrong tags" || return 1
    assert_jq "$result" '.structuredContent.capability.inputSchema.properties.path != null' "missing path property" || return 1
}

test_execute_tokenises_fixture() {
    create_fixture || return 1
    local relative_path="$REPLY"
    local args result output
    args="$(jq -cn --arg path "$relative_path" --arg cap "$CAPABILITY_ID" '{capability_id:$cap,arguments:{path:$path}}')"
    result="$(mcp_call_tool "execute_capability" "$args")" || { remove_fixture; fail_test "execute_capability failed"; return 1; }
    assert_jq "$result" '.isError != true and .structuredContent.success == true' "execution failed" || { remove_fixture; return 1; }
    output="$(print -r -- "$result" | jq -c '.structuredContent.output')"

    assert_jq "$result" '.structuredContent.output.fileLength == $expected' "wrong fileLength" --argjson expected "${#FIXTURE_SOURCE}" || { remove_fixture; return 1; }
    assert_jq "$result" '.structuredContent.output.range == {start:0,end:$expected}' "wrong range" --argjson expected "${#FIXTURE_SOURCE}" || { remove_fixture; return 1; }
    assert_jq "$result" '.structuredContent.output.hasMore == false' "unexpected hasMore" || { remove_fixture; return 1; }
    assert_jq "$result" '.structuredContent.output.totalTokens == (.structuredContent.output.tokens | length) and .structuredContent.output.returnedTokens == (.structuredContent.output.tokens | length)' "token counts mismatch" || { remove_fixture; return 1; }

    assert_jq "$result" 'any(.structuredContent.output.tokens[]; .kind == "LineComment" and .text == "// line comment function class")' "missing line comment token" || { remove_fixture; return 1; }
    assert_jq "$result" 'any(.structuredContent.output.tokens[]; .kind == "DocumentationComment" and .text == "/// documentation comment function")' "missing doc comment token" || { remove_fixture; return 1; }
    assert_jq "$result" 'any(.structuredContent.output.tokens[]; .kind == "BlockComment" and .text == "/* block comment class */")' "missing block comment token" || { remove_fixture; return 1; }
    assert_jq "$result" 'any(.structuredContent.output.tokens[]; .kind == "Identifier" and .text == "class")' "missing class identifier" || { remove_fixture; return 1; }
    assert_jq "$result" 'any(.structuredContent.output.tokens[]; .kind == "Identifier" and .text == "function")' "missing function identifier" || { remove_fixture; return 1; }
    assert_jq "$result" 'any(.structuredContent.output.tokens[]; .kind == "Number" and .text == "42")' "missing number token" || { remove_fixture; return 1; }
    assert_jq "$result" 'any(.structuredContent.output.tokens[]; .kind == "String" and .text == "\"class\"")' "missing string token" || { remove_fixture; return 1; }
    assert_jq "$result" 'all(.structuredContent.output.tokens[]; (.kind | startswith("Keyword")) | not)' "unexpected keyword token" || { remove_fixture; return 1; }

    local token line start end length expected_text actual_text
    while IFS= read -r line; do
        [[ -z "$line" ]] && continue
        start="${line%% *}"
        line="${line#* }"
        end="${line%% *}"
        actual_text="${line#* }"
        length=$(( end - start ))
        expected_text="${FIXTURE_SOURCE:$start:$length}"
        if [[ "$expected_text" != "$actual_text" ]]; then
            remove_fixture
            fail_test "offset mismatch at $start..$end: expected '$expected_text', got '$actual_text'"
            return 1
        fi
    done < <(print -r -- "$result" | jq -r '.structuredContent.output.tokens[] | "\(.start) \(.end) \(.text)"')
    remove_fixture
}

test_range_and_pagination_are_absolute() {
    create_fixture || return 1
    local relative_path="$REPLY"
    local full_args full_result full_output start end expected range_args range_result page_args page_result
    full_args="$(jq -cn --arg path "$relative_path" --arg cap "$CAPABILITY_ID" '{capability_id:$cap,arguments:{path:$path}}')"
    full_result="$(mcp_call_tool "execute_capability" "$full_args")" || { remove_fixture; fail_test "full execution failed"; return 1; }
    full_output="$(print -r -- "$full_result" | jq -c '.structuredContent.output')"

    start="$(print -r -- "$full_output" | jq -r '.tokens[2].start')"
    end="$(print -r -- "$full_output" | jq -r '.tokens[5].end')"
    expected="$(print -r -- "$full_output" | jq -c --argjson start "$start" --argjson end "$end" '[.tokens[] | select(.start >= $start and .end <= $end)]')"

    range_args="$(jq -cn --arg path "$relative_path" --arg cap "$CAPABILITY_ID" --argjson start "$start" --argjson end "$end" '{capability_id:$cap,arguments:{path:$path,start:$start,end:$end}}')"
    range_result="$(mcp_call_tool "execute_capability" "$range_args")" || { remove_fixture; fail_test "range execution failed"; return 1; }
    assert_jq "$range_result" '.structuredContent.success == true' "range execution failed" || { remove_fixture; return 1; }
    assert_jq "$range_result" '.structuredContent.output.range == {start:$start,end:$end}' "wrong range metadata" --argjson start "$start" --argjson end "$end" || { remove_fixture; return 1; }
    assert_jq "$range_result" '.structuredContent.output.tokens == $expected' "range tokens mismatch" --argjson expected "$expected" || { remove_fixture; return 1; }

    page_args="$(jq -cn --arg path "$relative_path" --arg cap "$CAPABILITY_ID" --argjson start "$start" --argjson end "$end" '{capability_id:$cap,arguments:{path:$path,start:$start,end:$end,offset:1,limit:2}}')"
    page_result="$(mcp_call_tool "execute_capability" "$page_args")" || { remove_fixture; fail_test "pagination execution failed"; return 1; }
    assert_jq "$page_result" '.structuredContent.output.tokens == $expected[1:3]' "pagination slice mismatch" --argjson expected "$expected" || { remove_fixture; return 1; }
    assert_jq "$page_result" '.structuredContent.output.totalTokens == ($expected | length)' "pagination total mismatch" --argjson expected "$expected" || { remove_fixture; return 1; }
    assert_jq "$page_result" '.structuredContent.output.hasMore == true' "pagination hasMore mismatch" || { remove_fixture; return 1; }
    remove_fixture
}

test_validation_errors_are_structured() {
    create_fixture || return 1
    local relative_path="$REPLY"
    local args result payload
    local -a cases
    local -a expected_codes
    cases=(
        '{}'
        "{\"path\":\"$relative_path.missing\"}"
        '{"path":"../outside.cs"}'
        "{\"path\":\"$relative_path\",\"start\":10,\"end\":5}"
        "{\"path\":\"$relative_path\",\"offset\":-1}"
    )
    expected_codes=(invalid_arguments file_not_found path_outside_project invalid_arguments invalid_arguments)

    local i
    for (( i = 1; i <= ${#cases}; i++ )); do
        args="$(jq -cn --arg cap "$CAPABILITY_ID" --argjson arguments "${cases[i]}" '{capability_id:$cap,arguments:$arguments}')"
        result="$(mcp_call_tool "execute_capability" "$args")" || { remove_fixture; fail_test "validation call $i failed"; return 1; }
        assert_jq "$result" '.structuredContent.success == false and .structuredContent.status == "failed"' "validation case $i did not fail" || { remove_fixture; return 1; }
        assert_jq "$result" '.structuredContent.errorCode == $code' "validation case $i error code" --arg code "${expected_codes[i]}" || { remove_fixture; return 1; }
    done
    remove_fixture
}

test_plugin_tags_are_listable() {
    refresh_catalog || { fail_test "refresh_catalog failed"; return 1; }
    local tags
    tags="$(plugin_tag_index)" || { fail_test "plugin_tag_index failed"; return 1; }
    assert_jq "$tags" 'map(.tag) | index("file.read") != null' "missing file.read tag" || return 1
    assert_jq "$tags" 'map(.tag) | index("file.parse") != null' "missing file.parse tag" || return 1
    assert_jq "$tags" 'map(select(.tag == "file.parse"))[0].actions | index("codeintelligence.file.tokens") != null' "tag missing action ownership" || return 1
}

test_plugin_catalog_lists_plugin_actions() {
    refresh_catalog || { fail_test "refresh_catalog failed"; return 1; }
    assert_jq "$CATALOG_CAPABILITIES" 'map(.id) | index("codeintelligence.file.tokens") != null' "plugin capability missing from catalog" || return 1
    assert_jq "$CATALOG_CAPABILITIES" 'map(select(.id == "codeintelligence.file.tokens"))[0].tags | index("file.parse") != null' "catalog capability missing tags" || return 1
}

run_tests() {
    check tools_list_is_compact test_tools_list_is_compact
    check unfiltered_discovery_is_rejected test_unfiltered_discovery_is_rejected
    check tag_narrowing_finds_capability test_tag_narrowing_finds_capability
    check capability_metadata_is_taggable_and_schemaed test_capability_metadata_is_taggable_and_schemaed
    check plugin_catalog_lists_plugin_actions test_plugin_catalog_lists_plugin_actions
    check plugin_tags_are_listable test_plugin_tags_are_listable
    check execute_tokenises_fixture test_execute_tokenises_fixture
    check range_and_pagination_are_absolute test_range_and_pagination_are_absolute
    check validation_errors_are_structured test_validation_errors_are_structured

    print
    print -r -- "$PASS_COUNT passed, $FAIL_COUNT failed"
    (( FAIL_COUNT == 0 ))
}

while (( $# > 0 )); do
    case "$1" in
        --test)
            RUN_TEST=1
            shift
            ;;
        --raw)
            RAW_OUTPUT=1
            shift
            ;;
        --home)
            (( $# >= 2 )) || die "Option --home requires a value."
            HOME_DIR="$2"
            shift 2
            ;;
        --keep-home)
            KEEP_HOME=1
            shift
            ;;
        --help|-h)
            print_help
            exit 0
            ;;
        *)
            die "Unknown option '$1'. Run scripts/runner.zsh --help."
            ;;
    esac
done

load_plugin_manifest
start_session

if (( RUN_TEST )); then
    if run_tests; then
        exit 0
    else
        exit 1
    fi
fi

interactive_loop
