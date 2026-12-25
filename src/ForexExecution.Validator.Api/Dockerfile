FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY Directory.Build.props ./
COPY src/ForexExecution.Validation/ src/ForexExecution.Validation/
COPY src/ForexExecution.Validator.Api/ src/ForexExecution.Validator.Api/
RUN dotnet publish src/ForexExecution.Validator.Api -c Release -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /publish .
USER app
EXPOSE 10000
ENTRYPOINT ["sh", "-c", "exec dotnet ForexExecution.Validator.Api.dll --urls http://0.0.0.0:${PORT:-10000}"]
