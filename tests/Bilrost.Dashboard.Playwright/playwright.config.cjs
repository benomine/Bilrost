const path = require("node:path");
const { defineConfig } = require("@playwright/test");

const sampleProject = path.resolve(
  __dirname,
  "../../samples/Bifrost.Sample.AspNetCore/Bifrost.Sample.AspNetCore.csproj",
);
const sampleFramework = process.env.BIFROST_SAMPLE_TFM ?? "net11.0";

if (!["net10.0", "net11.0"].includes(sampleFramework)) {
  throw new Error(`Unsupported BIFROST_SAMPLE_TFM: ${sampleFramework}`);
}

module.exports = defineConfig({
  testDir: ".",
  testMatch: "**/*.spec.cjs",
  workers: 1,
  outputDir: path.resolve(__dirname, "../../artifacts/test/Bifrost.Dashboard.Playwright"),
  use: {
    baseURL: "http://127.0.0.1:5138",
    headless: true,
  },
  webServer: {
    command: `dotnet run --project "${sampleProject}" --framework ${sampleFramework} --no-launch-profile`,
    cwd: path.dirname(sampleProject),
    env: {
      ASPNETCORE_ENVIRONMENT: "Development",
      ASPNETCORE_URLS: "http://127.0.0.1:5138",
      BIFROST_SAMPLE_DATA_DIRECTORY: path.resolve(
        __dirname,
        "../../artifacts/test/Bifrost.Dashboard.Playwright-data",
      ),
    },
    url: "http://127.0.0.1:5138/",
    reuseExistingServer: false,
    timeout: 120_000,
  },
});
