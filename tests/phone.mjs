// Run against a temporary profile with the silent chart made by fixture.sh.
import assert from "node:assert/strict";
import { chromium } from "playwright";

const browser = await chromium.launch({ executablePath: process.env.CHROMIUM });
try {
    const page = await browser.newPage({
        viewport: { width: 390, height: 844 },
        isMobile: true,
        hasTouch: true
    });
    const failures = [];
    page.on("pageerror", error => failures.push(error.message));
    page.on("response", response => {
        if (response.status() >= 400) failures.push(response.url());
    });

    await page.goto(process.argv[2] ?? "http://127.0.0.1:8000", { waitUntil: "networkidle" });
    await page.fill("#requester-name", "Guest");
    await page.click(".navbar-toggle");
    await page.click("#search-tab");
    await page.fill("#search-field", "Acceptance Test");
    await page.click("#search-database");
    await page.click("#searched-songs-0");

    const entry = page.locator("#playlist-songs-0");
    assert.match(await entry.innerText(), /Guest.*Studio.*Acceptance Test/);
    await entry.click();
    await page.click("#modal-remove-song");
    await entry.waitFor({ state: "detached" });
    assert.deepEqual(failures, []);
    console.log("The phone added and removed a request.");
} finally {
    await browser.close();
}
