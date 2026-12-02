; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
DISP001 | AspNetCore.Dispatcher | Warning | More than one handler for a request
DISP002 | AspNetCore.Dispatcher | Warning | Handler is not accessible to the generated registration
DISP003 | AspNetCore.Dispatcher | Info | Generic handler is not generated
DISP004 | AspNetCore.Dispatcher | Info | Open generic exception handler does not run under Native AOT
