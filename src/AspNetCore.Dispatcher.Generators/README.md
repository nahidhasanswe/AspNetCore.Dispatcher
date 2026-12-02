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

It registers request, void request, stream and notification handlers, validators, exception handlers and
actions, and pre/post processors, plus open generic handlers that map straight onto their interface. Generic
handlers it cannot register are reported as `DISP003`; register their assemblies with `AddDispatcher`.
Handlers that are abstract, or not accessible from your assembly (`DISP002`), are skipped.

See the [documentation](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/source-generator.md).
