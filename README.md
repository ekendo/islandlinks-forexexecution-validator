# ForexExecution Validator

ForexExecution Validator checks a manually entered EUR/USD setup for a USD account. It checks price relationships and risk and calculates position size in whole EUR units. The app saves strategies locally and shares rules-only JSON. A pass means the entered values meet the configured checks.

## Requirements

Use .NET 10, Node 24 with npm, JDK 21, Android SDK platforms 35 and 36, build-tools 35.0.1 and 36.0.0, and platform-tools. The build downloads dependencies from npm, NuGet and Gradle repositories. The source tree carries no dependency binaries.

## Run the API and tests

```sh
dotnet test ForexExecution.slnx -c Release
dotnet run --project src/ForexExecution.Validator.Api -- --urls http://127.0.0.1:5081
```

The API serves `GET /ready` and `POST /orders/validate`. It expects a take-profit price and USD equity and planned risk. See [strategy JSON](docs/validator-strategy.md) and [deployment](docs/deployment.md).

## Android

```sh
cd apps/validator
npm ci
npm test
npm run typecheck
npm run android:build
adb reverse tcp:5081 tcp:5081
```

The local profile uses the Android loopback address. To build the HTTPS profile, set `VALIDATOR_API_BASE_URL` to a Validator origin you operate and run `npm run android:tester`. Build output stays outside version control.

[Apache-2.0 license](LICENSE) · [Third-party notices](NOTICE) · [Dependency review](docs/dependency-review.md)
