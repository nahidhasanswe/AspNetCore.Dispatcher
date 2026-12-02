# AspNet.Core.Dispatcher.Generators

Compile-time handler registration for [AspNet.Core.Dispatcher](https://github.com/nahidhasanswe/AspNetCore.Dispatcher).

```shell
dotnet add package AspNet.Core.Dispatcher.Generators --prerelease
```

The generator finds your request, notification and stream handlers and emits one registration method named
after your assembly (assembly `MyCompany.Orders` gives `AddMyCompanyOrdersDispatcherHandlers`):

```csharp
services.AddDispatcherCore(cfg => cfg.AddValidationBehavior())   // no assembly scan
        .AddMyCompanyOrdersDispatcherHandlers();                 // generated
```

Nothing is scanned at startup, and the first send of each message does no `MakeGenericType` or `Activator`.

Phase 1 covers request, void request, notification and stream handlers. Validators, exception handlers,
pre/post processors and open generic handlers are not generated yet: register those the usual way. Handlers
that are generic, abstract, or not accessible from your assembly are skipped.
