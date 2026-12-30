#!/bin/bash
set -eE

PROJECT_PATH="${PROJECT_PATH:-.}"
TEST_RESULTS="${TEST_RESULTS:-TestResults.xml}"
ROSLYNATOR_ANALYZERS="${ROSLYNATOR_ANALYZERS:-$HOME/.nuget/packages/roslynator.analyzers/4.12.9/analyzers/dotnet/roslyn4.7/cs}"
MEMBER_ORDER_ANALYZER_PROJECT="${MEMBER_ORDER_ANALYZER_PROJECT:-Tools/Rebellion.Analyzers/Rebellion.Analyzers.csproj}"
MEMBER_ORDER_ANALYZER="${MEMBER_ORDER_ANALYZER:-Tools/Rebellion.Analyzers/bin/Release/netstandard2.0/Rebellion.Analyzers.dll}"
MEMBER_ORDER_ANALYZER_TEST_PROJECT="${MEMBER_ORDER_ANALYZER_TEST_PROJECT:-Tools/Rebellion.Analyzers.Tests/Rebellion.Analyzers.Tests.csproj}"
ARCHITECTURE_TEST_PROJECT="${ARCHITECTURE_TEST_PROJECT:-Tools/Rebellion.Architecture.Tests/Rebellion.Architecture.Tests.csproj}"
MEMBER_ORDER_LINT_PROJECT="${MEMBER_ORDER_LINT_PROJECT:-MemberOrder.Lint.csproj}"
RUNTIME_LINT_PROJECT="${RUNTIME_LINT_PROJECT:-RuntimeAssemblies.Lint.csproj}"
EDITOR_LINT_PROJECT="${EDITOR_LINT_PROJECT:-EditorAssembly.Lint.csproj}"
UNITY_TEST_REFERENCES="${UNITY_TEST_REFERENCES:-$(cd "$PROJECT_PATH" && pwd)/Tools/UnityTestReferences.targets}"

set_dotnet_root() {
    if [ -n "$DOTNET_ROOT" ] || ! command -v dotnet >/dev/null 2>&1; then
        return
    fi

    sdk_base="$(dotnet --info 2>/dev/null | sed -n 's/.*Base Path:[[:space:]]*//p' | sed 's/^[[:space:]]*//;s/[[:space:]]*$//')"
    if [ -n "$sdk_base" ]; then
        export DOTNET_ROOT="$(dirname "$(dirname "$sdk_base")")"
    fi
}

set_platform_defaults() {
    case "$(uname -s)" in
        Darwin)
            UNITY="${UNITY:-/Applications/Unity/Hub/Editor/6000.4.12f1/Unity.app/Contents/MacOS/Unity}"
            FRAMEWORK_PATH="${FRAMEWORK_PATH:-/Applications/Unity/Hub/Editor/6000.4.12f1/Unity.app/Contents/Resources/Scripting/MonoBleedingEdge/lib/mono/4.7.1-api}"
            ;;
        Linux)
            UNITY="${UNITY:-$HOME/Unity/Hub/Editor/6000.4.12f1/Editor/Unity}"
            FRAMEWORK_PATH="${FRAMEWORK_PATH:-}"
            ;;
        MINGW*|MSYS*|CYGWIN*)
            UNITY="${UNITY:-C:/Program Files/Unity/Hub/Editor/6000.4.12f1/Editor/Unity.exe}"
            FRAMEWORK_PATH="${FRAMEWORK_PATH:-}"
            ;;
        *)
            echo "Unknown platform: $(uname -s). Set UNITY env var manually."
            exit 1
            ;;
    esac
}

require_command() {
    if ! command -v "$1" >/dev/null 2>&1; then
        echo "FAIL: '$1' is required but is not installed."
        exit 1
    fi
}

run_unity_tests() {
    local suite="$1"
    shift
    local filter_args=()
    case "$suite" in
        core)  filter_args=(-testCategory '!^RequiresMedia$') ;;
        media) filter_args=(-testCategory '^RequiresMedia$') ;;
    esac
    # Unity recreates Temp on launch, keeping test settings and saves local to this checkout.
    local platform results project_dir
    project_dir="$(cd "$PROJECT_PATH" && pwd)"
    for platform in EditMode PlayMode; do
        results="$TEST_RESULTS"
        local setup_args=()
        if [ "$platform" = EditMode ]; then
            if [ "$suite" != core ]; then
                setup_args=(-executeMethod UIBuilderMenu.BuildAll)
            fi
        else
            results="${TEST_RESULTS%.xml}-playmode.xml"
        fi
        rm -f -- "$results"
        "$UNITY" \
            -runTests \
            -testPlatform "$platform" \
            "${setup_args[@]}" \
            "${filter_args[@]}" \
            -projectPath "$project_dir" \
            -userDataPath "$project_dir/Temp" \
            -testResults "$results" \
            -batchmode \
            -nographics \
            "$@"

        if [ ! -s "$results" ]; then
            echo "FAIL: Unity exited without writing test results: $results"
            return 1
        fi
    done
}

parse_coverage_percent() {
    local tag="$1"
    local summary_xml="$2"

    sed -n "s:.*<$tag>\\([0-9.]*\\)</$tag>.*:\\1:p" "$summary_xml" | head -n 1
}

assert_decimal() {
    local label="$1"
    local value="$2"
    local source_path="$3"

    if ! [[ "$value" =~ ^[0-9]+(\.[0-9]+)?$ ]]; then
        echo "FAIL: could not parse $label from $source_path (got '$value')"
        exit 1
    fi
}

assert_coverage_threshold() {
    local label="$1"
    local actual="$2"
    local threshold="$3"

    if awk -v actual="$actual" -v threshold="$threshold" 'BEGIN { exit !(actual < threshold) }'; then
        echo "FAIL: $label coverage ${actual}% is below threshold ${threshold}%"
        return 1
    fi

    return 0
}

run_roslynator() {
    dotnet tool run roslynator -- "$@"
}

set_dotnet_root
set_platform_defaults

usage() {
    echo "Usage: ./build.sh [command]"
    echo ""
    echo "Commands:"
    echo "  contracts [schema]  Generate result subscriptions and optionally update game-events.xsd"
    echo "  format    Check formatting with CSharpier"
    echo "  lint      Run Roslynator static analysis"
    echo "  test      Run EditMode and PlayMode tests via Unity"
    echo "  test-core Run EditMode and PlayMode tests without private media"
    echo "  test-media Run the tests that require the shipped media or generated UI"
    echo "  coverage  Run EditMode and PlayMode tests with code coverage report"
    echo "  build     Build standalone player"
    echo "  clean     Remove build artifacts"
    echo "  all       Run format + lint + test"
    exit 1
}

do_contracts() {
    (cd "$PROJECT_PATH" && dotnet run --project Tools/ResultContracts -- "$@")
}

do_format() {
    echo "=== Format ==="
    dotnet tool restore
    do_contracts --check
    dotnet csharpier check Assets/
    echo ""
    echo "Format check complete."
}

do_lint() {
    require_command rg
    dotnet tool restore
    dotnet build "$MEMBER_ORDER_ANALYZER_PROJECT" --configuration Release --verbosity quiet
    dotnet test "$MEMBER_ORDER_ANALYZER_TEST_PROJECT" --configuration Release --verbosity quiet

    local extra_args=()
    if [ -n "$FRAMEWORK_PATH" ]; then
        extra_args+=("-p:FrameworkPathOverride=$FRAMEWORK_PATH")
    fi

    # Full compilation check; only runs locally where Unity has generated the project files.
    # In CI the Unity test runner already proves compilation, so this is skipped.
    if [ -f Rebellion.App.csproj ]; then
        # Unity-generated projects reference package assemblies through Temp/bin. Populate that
        # directory from Unity's successful compilation before asking dotnet to compile only the
        # repository-owned assemblies; some Unity packages require Unity's compiler toolchain.
        if [ -d Library/ScriptAssemblies ]; then
            mkdir -p Temp/bin/Debug
            cp Library/ScriptAssemblies/*.dll Temp/bin/Debug/
        fi

        # Unity-generated projects share output/intermediate directories, so parallel MSBuild can
        # race dependencies and report missing metadata from another project still being compiled.
        dotnet build Rebellion.InputActions.csproj \
            -maxcpucount:1 \
            -verbosity:normal \
            "${extra_args[@]}"
        local runtime_projects=(
            Rebellion.Util
            Rebellion.SceneGraph
            Rebellion.Game
            Rebellion.UserSettings
            Rebellion.Saves
            Rebellion.Content
            Rebellion.Generation
            Rebellion.Analytics
            Rebellion.Tactical.Core
            Rebellion.Gameplay
            Rebellion.AI
            Rebellion.Sessions
            Rebellion.Networking.Transport
            Rebellion.Multiplayer
            Rebellion.App
        )
        for runtime_project in "${runtime_projects[@]}"; do
            if [ ! -f "$runtime_project.csproj" ]; then
                echo "Missing Unity-generated runtime project: $runtime_project.csproj" >&2
                exit 1
            fi

            echo "=== $runtime_project ==="
            dotnet build "$runtime_project.csproj" \
                --no-dependencies \
                -maxcpucount:1 \
                -verbosity:normal \
                "${extra_args[@]}"
        done
        echo ""
        if [ -f ContentPackEditorAssembly.csproj ]; then
            echo "=== ContentPackEditorAssembly ==="
            dotnet build ContentPackEditorAssembly.csproj \
                --no-dependencies \
                -maxcpucount:1 \
                -verbosity:normal \
                "${extra_args[@]}"
            echo ""
        fi
        for test_project in UnitTests.csproj PlayModeTests.csproj NativeAudit.csproj; do
            if [ ! -f "$test_project" ]; then
                continue
            fi

            echo "=== ${test_project%.csproj} ==="
            dotnet build "$test_project" \
                --no-dependencies \
                -maxcpucount:1 \
                -verbosity:normal \
                -p:CustomAfterMicrosoftCommonTargets="$UNITY_TEST_REFERENCES" \
                "${extra_args[@]}"
            echo ""
        done

        echo "=== Architecture Tests ==="
        architecture_output="$(dirname "$ARCHITECTURE_TEST_PROJECT")/bin/Debug/net8.0"
        case "$(uname -s)" in
            Darwin)
                unity_engine_assemblies="$(dirname "$UNITY")/../Resources/Scripting/Managed/UnityEngine"
                if [ ! -d "$unity_engine_assemblies" ]; then
                    unity_engine_assemblies="$(dirname "$UNITY")/../Managed/UnityEngine"
                fi
                ;;
            *)
                unity_engine_assemblies="$(dirname "$UNITY")/Data/Managed/UnityEngine"
                ;;
        esac
        dotnet build "$ARCHITECTURE_TEST_PROJECT" \
            --configuration Debug \
            --verbosity quiet \
            -p:BuildProjectReferences=false
        if [ ! -d "$unity_engine_assemblies" ]; then
            echo "FAIL: Unity engine assemblies were not found at $unity_engine_assemblies."
            exit 1
        fi
        cp "$unity_engine_assemblies"/*.dll "$architecture_output"/
        dotnet test "$ARCHITECTURE_TEST_PROJECT" \
            --configuration Debug \
            --verbosity quiet \
            --no-build
        echo ""
    fi

    echo "=== Format Rules ==="
    dotnet restore "$EDITOR_LINT_PROJECT"
    dotnet format "$EDITOR_LINT_PROJECT" style --verify-no-changes --severity error --no-restore
    echo ""

    echo "=== Naming Rules ==="
    if rg -n -P "private\\s+const\\s+[^=;]+?\\s+(?!_)[A-Za-z][A-Za-z0-9_]*\\s*=" Assets/Scripts Assets/Tests -g "*.cs"; then
        echo "Private constants must use _camelCase names."
        exit 1
    fi
    echo ""

    # Roslynator uses a committed portable project file so it works in CI without Unity.
    # Two passes: warnings are displayed but don't fail; errors do fail.
    echo "=== Roslynator ==="
    run_roslynator analyze "$RUNTIME_LINT_PROJECT" \
        --analyzer-assemblies "$ROSLYNATOR_ANALYZERS" \
        --ignored-diagnostics CS0103 CS0234 CS0246 \
        --severity-level warning || true
    run_roslynator analyze "$RUNTIME_LINT_PROJECT" \
        --analyzer-assemblies "$ROSLYNATOR_ANALYZERS" \
        --ignored-diagnostics CS0103 CS0234 CS0246 \
        --severity-level error
    run_roslynator analyze "$EDITOR_LINT_PROJECT" \
        --analyzer-assemblies "$ROSLYNATOR_ANALYZERS" \
        --ignored-diagnostics CS0103 CS0234 CS0246 \
        --severity-level warning || true
    run_roslynator analyze "$EDITOR_LINT_PROJECT" \
        --analyzer-assemblies "$ROSLYNATOR_ANALYZERS" \
        --ignored-diagnostics CS0103 CS0234 CS0246 \
        --severity-level error
    echo ""

    echo "=== Repository Analyzers ==="
    dotnet restore "$MEMBER_ORDER_LINT_PROJECT"
    run_roslynator analyze "$MEMBER_ORDER_LINT_PROJECT" \
        --analyzer-assemblies "$MEMBER_ORDER_ANALYZER" \
        --ignore-analyzer-references \
        --ignore-compiler-diagnostics \
        --supported-diagnostics REB0001 REB0002 REB0003 REB0004 REB0005 REB0006 REB0007 REB0008 REB0009 REB0010 REB0011 REB0013 REB0014 REB0015 REB0016 REB0017 REB0018 REB0019 \
        --severity-level error
    echo ""
    echo "Lint complete."
}

do_test() {
    run_unity_tests "$1" -releaseCodeOptimization
    echo "Test results written to $TEST_RESULTS and ${TEST_RESULTS%.xml}-playmode.xml"
}

do_coverage() {
    require_command awk

    local coverage_dir="${COVERAGE_DIR:-Coverage}"
    run_unity_tests all \
        -debugCodeOptimization \
        -enableCodeCoverage \
        -coverageResultsPath "$coverage_dir" \
        -coverageOptions "generateHtmlReport;assemblyFilters:+GameAssembly,+Rebellion.*,-Rebellion.InputActions,-Rebellion.Build.Editor"
    echo "Coverage report written to $coverage_dir/Report/index.html"

    # Keep thresholds in sync with .github/workflows/unity-tests.yml
    local summary_xml="$coverage_dir/Report/Summary.xml"
    local line_threshold=79.0
    local method_threshold=87.8

    if [ ! -f "$summary_xml" ]; then
        echo "Coverage summary not found at $summary_xml"
        exit 1
    fi

    local line_pct method_pct
    line_pct=$(parse_coverage_percent Linecoverage "$summary_xml")
    method_pct=$(parse_coverage_percent Methodcoverage "$summary_xml")

    assert_decimal "line coverage" "$line_pct" "$summary_xml"
    assert_decimal "method coverage" "$method_pct" "$summary_xml"

    printf "Line coverage:   %s%% (threshold %s%%)\n" "$line_pct" "$line_threshold"
    printf "Method coverage: %s%% (threshold %s%%)\n" "$method_pct" "$method_threshold"

    local failed=0
    if ! assert_coverage_threshold line "$line_pct" "$line_threshold"; then
        failed=1
    fi
    if ! assert_coverage_threshold method "$method_pct" "$method_threshold"; then
        failed=1
    fi

    if [ "$failed" = "1" ]; then
        exit 1
    fi

    echo "OK: all coverage thresholds met"
}

default_build_target() {
    case "$(uname -s)" in
        Darwin)
            echo "StandaloneOSX"
            ;;
        Linux)
            echo "StandaloneLinux64"
            ;;
        MINGW*|MSYS*|CYGWIN*)
            echo "StandaloneWindows64"
            ;;
        *)
            echo "Unknown platform: $(uname -s). Set BUILD_TARGET env var manually."
            exit 1
            ;;
    esac
}

default_build_player_path() {
    case "$(uname -s)" in
        Darwin)
            echo "build/rebellion2.app"
            ;;
        Linux)
            echo "build/rebellion2.x86_64"
            ;;
        MINGW*|MSYS*|CYGWIN*)
            echo "build/rebellion2.exe"
            ;;
        *)
            echo "Unknown platform: $(uname -s). Set BUILD_PLAYER_PATH env var manually."
            exit 1
            ;;
    esac
}

default_build_architecture() {
    # Windows x64 and ARM64 players share the StandaloneWindows64 target. Build for the host CPU
    # so the result runs natively on the machine that produced it. Git Bash is an emulated x64
    # process on Windows on Arm, so PROCESSOR_ARCHITECTURE reports AMD64 there; MSYS2 marks the
    # real host by appending -ARM64 to the kernel name.
    case "$(uname -s):${PROCESSOR_ARCHITEW6432:-${PROCESSOR_ARCHITECTURE:-}}" in
        *-ARM64:*|*:ARM64|*:arm64)
            echo "arm64"
            ;;
        *)
            echo "x64"
            ;;
    esac
}

do_build() {
    local build_target="${BUILD_TARGET:-$(default_build_target)}"
    local build_player_path="${BUILD_PLAYER_PATH:-$(default_build_player_path)}"
    local resolved_player_path
    local build_architecture="x64"
    local architecture_args=()

    if [ "$build_target" = "StandaloneWindows64" ]; then
        build_architecture="${BUILD_ARCHITECTURE:-$(default_build_architecture)}"
        case "$build_architecture" in
            x64|arm64)
                ;;
            *)
                echo "FAIL: BUILD_ARCHITECTURE must be x64 or arm64 (got '$build_architecture')."
                exit 1
                ;;
        esac
        architecture_args=(-buildArchitecture "$build_architecture")
    elif [ -n "${BUILD_ARCHITECTURE:-}" ] && [ "$BUILD_ARCHITECTURE" != "x64" ]; then
        echo "FAIL: BUILD_ARCHITECTURE=$BUILD_ARCHITECTURE is only supported for StandaloneWindows64."
        exit 1
    fi

    case "$build_player_path" in
        /*|[A-Za-z]:/*)
            resolved_player_path="$build_player_path"
            ;;
        *)
            resolved_player_path="$PROJECT_PATH/$build_player_path"
            ;;
    esac

    local event_schema="Assets/Content/Application/Schemas/game-events.xsd"
    if [ -f "$PROJECT_PATH/$event_schema" ]; then
        do_contracts "$event_schema"
    else
        do_contracts
    fi

    "$UNITY" \
        -batchmode \
        -nographics \
        -projectPath "$PROJECT_PATH" \
        -buildTarget "$build_target" \
        -executeMethod StandalonePlayerBuild.Build \
        -buildPlayerPath "$build_player_path" \
        "${architecture_args[@]}" \
        -quit

    if [ ! -e "$resolved_player_path" ]; then
        echo "FAIL: player build output not found at $resolved_player_path"
        exit 1
    fi

    require_command "${PYTHON:-python3}"
    local game_artifact_name
    game_artifact_name="$(basename "$resolved_player_path")"
    "${PYTHON:-python3}" "$PROJECT_PATH/Tools/package_desktop.py" \
        --platform "$build_target" --build-dir "$(dirname "$resolved_player_path")" \
        --game-name "${game_artifact_name%.*}" --architecture "$build_architecture"

    echo "Build complete: $resolved_player_path"
}

do_clean() {
    rm -rf build/
    rm -f "$TEST_RESULTS"
    echo "Clean complete."
}

do_all() {
    trap 'echo ""; echo "Resist the dark side and fix those tests..."' ERR
    do_format
    do_lint
    do_coverage
    echo ""
    echo "Your tests pass. The force is strong with this one."
}

case "${1:-}" in
    contracts) shift; do_contracts "$@" ;;
    format)    do_format ;;
    lint)      do_lint ;;
    test)     do_test all ;;
    test-core) do_test core ;;
    test-media) do_test media ;;
    coverage) do_coverage ;;
    build)    do_build ;;
    clean)    do_clean ;;
    all)      do_all ;;
    "")       do_all ;;
    *)        usage ;;
esac
