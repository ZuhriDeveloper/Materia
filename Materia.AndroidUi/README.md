# Materia.AndroidUi

Native Android cashier app (Kotlin, Jetpack Compose) for `Materia.WebApi`. It covers one
workflow: the sales page (`/pos` in the web client), plus the sign-in it needs.

- Search by name, SKU or barcode; scan with the camera or a USB/Bluetooth scanner; order by voice
- Units, color variants, price and quantity per line
- Registered customers, delivery, discount, PPN, cash with change, transfer, QRIS, debit, credit (bon)
- Print the receipt or Surat Jalan through Android's print dialog

## Run

Requires Android Studio 2025.1.4 or newer, or JDK 17+ and Android SDK 36.

1. Start the backend: `dotnet run --project Materia.AppHost`
2. Open this folder in Android Studio and run `app` on an emulator.

Debug builds call `http://10.0.2.2:5166/`, which is the development machine as seen from the
emulator. On a phone connected by USB, forward the port and point the app at it:

```
adb reverse tcp:5166 tcp:5166
./gradlew installDebug -PmateriaApiBaseUrl=http://localhost:5166/
```

## Test and release

```
./gradlew testDebugUnitTest lintDebug
./gradlew assembleRelease -PmateriaApiBaseUrl=https://<api-host>/
```

Release builds require an HTTPS address. Signing is not configured yet, so the APK is unsigned.

## Code

| Package | Contents |
|---|---|
| `data` | API client, models, stored session |
| `login` | Sign-in |
| `sale` | Cart rules, view model, screens, printing, voice recording |
| `ui` | Theme, formatting, shared input fields |

`sale/Cart.kt` mirrors the totals in `Materia.Domain/Sales/Sale.cs`. Change them together.

A sale whose request fails without a clear answer is never resent automatically: the API has no
idempotency key, so the cashier is asked to check whether it was recorded first.
