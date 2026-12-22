# An enum in a request body could still be read by a comma list, by repeating its key or changing the body's encoding

- **Found:** 2026-12-22
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-22

A review of a derived product's merge of `EnumNamesMiddleware` found it. No route here gives a caller anything they could not already send by name.

## What was wrong

The middleware read the body its own way. It checked the first of two keys that differ only in case, where the binder keeps the last, so `{ "status": "Pending", "Status": "Confirmed,Processing" }` was read as Shipped. It parsed the bytes as UTF-8 and left a body it could not parse to the framework, which transcodes UTF-16 and binds it. A key repeated in the same case threw an `ArgumentException` out of the check. A body holding text that is no text (a lone surrogate, a byte outside UTF-8) also threw, and was answered 500 where the framework answers 400, on the anonymous client events route too. It now reads the body with the charset the request names and checks every member that a property could bind. `ARepeatedKey_IsCheckedEachTime` and `ABodyInAnotherEncoding_IsCheckedAsTheBinderReadsIt` in `EnumNamesMiddlewareTests` failed before it, and so did `TextThatIsNoText_IsLeftToTheFrameworksOwnRefusal` and `ABytePastUtf8_IsLeftToTheFrameworksOwnRefusal`.
