# C# gRPC rules

Applies when writing a `.proto` file, the assembly that holds one, or the
implementation of a gRPC service.
The general rules in [csharp-coding-rules.md](csharp-coding-rules.md) still apply.

- The contract is its own assembly, `<Prefix>.Protocols.<Stack>` —
  `Protocols.Grpc` — holding the `.proto` files, the generated code and the
  conversions to the domain types, and referencing the domain assembly and
  nothing else: the domain carries no wire package, the compiler holds that
  line, and a second stack is a sibling that never references the first.
  The `csharp_namespace` is that assembly's root plus `.V1`; the proto
  package is the versioned API name (`<org>.<product>.v1`), named for the
  API and not the transport, because the package is what goes on the wire.
  Both carry the version from the first draft: renaming either later changes
  every generated type, and renaming the package changes the wire. The
  language-neutral rule, and what crosses between the generated types and the
  domain, is [`../architecture.md`](../architecture.md).
- Services are named by area — `Streams`, `Subscriptions` — never after the
  product, which clashes with the namespace, and never after a domain type,
  which clashes with the type. Enums and messages that mirror a domain type
  get a wire-specific name (`ReadDirection`, `StreamBounds`).
- One folder holds every `.proto`, split by area the way the reference
  protocol is; the `Protobuf` item sets `ProtoRoot` to that folder so the
  files can import each other, and a file that holds only messages sets
  `GrpcServices="None"`, or its empty generated file fails `SA1518`.
- Errors cross the wire as `google.rpc.Status` with an `ErrorInfo` detail
  whose reason is an enum in the contract; the client maps reasons to the
  shared exceptions and leaves unknown reasons as the transport exception.
- **A gRPC service implementation is named for its proto service plus
  `Service`, and overrides the rpc names as generated.**
  `TenantsService : Tenants.TenantsBase` with `override Task<TenantResponse> Create(...)`,
  not `TenantService` and not `CreateAsync`: the chain from proto to generated
  base to implementation reads as one thing and is found from either end. The
  plural is the proto's, not a breach of the singular unit noun, which the
  types behind the implementation keep (`TenantStore`, `Tenant`,
  `TenantManager`). Generated names are the generator's and are never wrapped
  or renamed for style.
