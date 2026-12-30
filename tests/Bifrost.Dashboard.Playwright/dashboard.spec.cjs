const { expect, test } = require("@playwright/test");

async function donutCenterFill(page) {
  return page.locator("fluent-donut-chart").evaluate((chart) => {
    const text = chart.shadowRoot?.querySelector(".text-inside-donut");
    return text ? getComputedStyle(text).fill : null;
  });
}

async function hasOpaqueBackground(element) {
  const background = await element.evaluate((node) => getComputedStyle(node).backgroundColor);
  return !background.startsWith("rgba(") && !background.includes(" / ");
}

test("signs in, sorts executions, switches themes, and filters jobs by name", async ({ page }) => {
  await page.goto("/dev-login");
  await page.waitForLoadState("networkidle");

  await expect(page).toHaveURL(/\/bifrost$/);
  await expect(page.getByRole("heading", { name: "Bifrost dashboard" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "dashboard-demo" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "dashboard-failed-demo" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "dashboard-running-demo" })).toBeVisible();
  await expect(page.locator('[aria-label="Latest executions for dashboard-demo"]')).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Job" }).first()).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Instance ID" }).first()).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Execution ID" }).first()).toBeVisible();
  const instanceIdHeader = page.getByRole("columnheader", { name: "Instance ID" }).first();
  const instanceIdCells = page.locator(
    '[aria-label="Latest executions for dashboard-demo"] tbody tr td:nth-child(2)',
  );
  await instanceIdHeader.click();
  await expect(instanceIdHeader).toHaveAttribute("aria-sort", "ascending");
  const ascendingIds = (await instanceIdCells.allTextContents()).map((value) => Number(value.trim()));
  expect(ascendingIds.length).toBeGreaterThan(1);
  expect(ascendingIds).toEqual([...ascendingIds].sort((a, b) => a - b));
  await instanceIdHeader.click();
  await expect(instanceIdHeader).toHaveAttribute("aria-sort", "descending");
  const descendingIds = (await instanceIdCells.allTextContents()).map((value) => Number(value.trim()));
  expect(descendingIds).toEqual([...descendingIds].sort((a, b) => b - a));
  const stepsHeader = page.getByRole("columnheader", { name: "Steps" }).first();
  await stepsHeader.click();
  await expect(stepsHeader).toHaveAttribute("aria-sort", "ascending");
  await expect(page.locator("fluent-donut-chart svg")).toBeVisible();
  await expect(page.locator("fluent-line-chart svg")).toBeVisible();
  await expect(page.getByRole("option", { name: "All executions" })).toBeVisible();

  await page.setViewportSize({ width: 853, height: 768 });
  const chartCards = page.locator(".chart-card");
  const donutBox = await chartCards.nth(0).boundingBox();
  const lineBox = await chartCards.nth(1).boundingBox();
  expect(donutBox).not.toBeNull();
  expect(lineBox).not.toBeNull();
  expect(Math.abs(lineBox.y - donutBox.y)).toBeLessThan(2);
  expect(lineBox.x).toBeGreaterThan(donutBox.x);

  const dashboard = page.locator(".dashboard-shell");
  const card = page.locator(".dashboard-card").first();
  const refreshButton = page.getByRole("button", { name: "Refresh" });
  await expect(dashboard).toHaveAttribute("data-theme", "light");
  await expect(dashboard).toHaveCSS("background-color", "rgb(236, 239, 244)");
  await expect(card).toHaveCSS("background-color", "rgb(255, 255, 255)");
  await expect(refreshButton).toHaveCSS("background-color", "rgb(94, 129, 172)");
  await expect.poll(() => donutCenterFill(page)).toBe("rgb(46, 52, 64)");

  const paginatorButton = page.locator(".pagination-row fluent-button").first();
  if (await paginatorButton.count()) {
    await expect.poll(() => paginatorButton.evaluate((button) =>
      getComputedStyle(button).getPropertyValue("--colorNeutralBackground1").trim(),
    )).toBe("#e5e9f0");
  }

  const completedBadge = page.locator(".status-badge.completed").first();
  await expect(completedBadge).toBeVisible();
  await expect(completedBadge).toHaveCSS("color", "rgb(76, 107, 60)");
  expect(await hasOpaqueBackground(completedBadge)).toBe(true);
  const badgeFitsCell = await completedBadge.evaluate((badge) => {
    const cell = badge.closest("td");
    const badgeRect = badge.getBoundingClientRect();
    const cellRect = cell.getBoundingClientRect();
    return badgeRect.top >= cellRect.top && badgeRect.bottom <= cellRect.bottom;
  });
  expect(badgeFitsCell).toBe(true);
  await expect(page.locator(".status-badge.failed").first()).toBeVisible();
  await expect(page.locator(".status-badge.running").first()).toBeVisible();
  const cellPadding = await page.locator("tbody td").first().evaluate((cell) =>
    Number.parseFloat(getComputedStyle(cell).paddingTop),
  );
  expect(cellPadding).toBeGreaterThan(8);
  expect(cellPadding).toBeLessThan(13);

  const autoRefresh = page.getByRole("checkbox", { name: "Enable auto-refresh" });
  await expect(autoRefresh).toBeChecked();
  await autoRefresh.uncheck();
  await autoRefresh.check();

  await page.getByRole("button", { name: "Switch to dark theme" }).click();
  await expect(dashboard).toHaveAttribute("data-theme", "dark");
  const paginationRow = page.locator(".pagination-row").first();
  await expect(paginationRow).toHaveAttribute("data-theme", "dark");
  if (await paginatorButton.count()) {
    await expect.poll(() => paginatorButton.evaluate((button) =>
      getComputedStyle(button).getPropertyValue("--colorNeutralBackground1").trim(),
    )).toBe("#434c5e");
  }
  await expect(dashboard).toHaveCSS("background-color", "rgb(46, 52, 64)");
  await expect(card).toHaveCSS("background-color", "rgb(59, 66, 82)");
  await expect(refreshButton).toHaveCSS("background-color", "rgb(136, 192, 208)");
  await expect(page.locator("tbody td").first()).toHaveCSS("color", "rgb(236, 239, 244)");
  await expect(completedBadge).toHaveCSS("color", "rgb(163, 190, 140)");
  expect(await hasOpaqueBackground(completedBadge)).toBe(true);
  await expect.poll(() => donutCenterFill(page)).toBe("rgb(236, 239, 244)");

  await page.getByRole("button", { name: "Switch to light theme" }).click();
  await expect(dashboard).toHaveAttribute("data-theme", "light");

  expect(await dashboard.evaluate((element) => element.scrollHeight > element.clientHeight)).toBe(true);
  await dashboard.evaluate((element) => element.scrollTo(0, element.scrollHeight));
  await expect(page.locator(".last-refreshed")).toBeInViewport();

  const jobFilter = page.getByRole("searchbox", { name: "Filter jobs" });
  await jobFilter.fill("no-such-job");
  await expect(page.locator(".job-card")).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "No matching jobs" })).toBeVisible();
  await expect(page.locator(".job-filter-count")).toHaveText("0 of 3 jobs");

  await jobFilter.fill("DASHBOARD");
  await expect(page.getByRole("heading", { name: "dashboard-demo" })).toBeVisible();
  await expect(page.locator(".job-filter-count")).toHaveText("3 of 3 jobs");
});

test("keeps bottom spacing on desktop and mobile", async ({ page }) => {
  await page.goto("/dev-login");
  await page.waitForLoadState("networkidle");

  const dashboard = page.locator(".bifrost-dashboard");
  await expect(dashboard).toHaveCSS("padding-bottom", "64px");

  await page.setViewportSize({ width: 390, height: 844 });
  await expect(dashboard).toHaveCSS("padding-bottom", "40px");
  const chartColumns = await page.locator(".chart-grid").evaluate((grid) =>
    getComputedStyle(grid).gridTemplateColumns.split(" ").length,
  );
  expect(chartColumns).toBe(1);
});

test("refreshes job history automatically", async ({ page }) => {
  test.setTimeout(50_000);
  await page.goto("/dev-login");
  await page.waitForLoadState("networkidle");

  const refreshedAt = page.locator("time.last-refreshed");
  const initialTimestamp = await refreshedAt.getAttribute("datetime");
  expect(initialTimestamp).not.toBeNull();
  await expect.poll(() => refreshedAt.getAttribute("datetime"), { timeout: 40_000 })
    .not.toBe(initialTimestamp);
});
