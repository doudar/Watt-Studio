import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { basename, join } from "node:path";
import test from "node:test";
import { publish } from "./release.mjs";

const win = "Watt-Studio-2.1.4-win-x64.msi", mac = "Watt-Studio-2.1.4-osx-arm64.pkg";
const web = "Watt-Studio.html", sums = "SHA256SUMS.txt";
const digest = bytes => createHash("sha256").update(bytes).digest("hex");

function fixture(t, head = "commit") {
    const dir = mkdtempSync(join(tmpdir(), "watt-release-"));
    t.after(() => rmSync(dir, { recursive: true, force: true }));
    const env = { VERSION: "2.1.4", GITHUB_SHA: "commit", GITHUB_REPOSITORY: "owner/repo" };
    const assets = new Map(), edits = [];
    let release;
    function gh(command, action, tag, ...args) {
        if (command === "api") {
            if (action === "--method") {
                assert.equal(tag, "DELETE");
                assert.deepEqual(args, ["repos/owner/repo/releases/assets/17"]);
                assert.equal(assets.get(mac), null);
                assets.delete(mac);
                return;
            }
            if (action === "repos/owner/repo/git/ref/heads/main") return head + "\n";
            assert.equal(action, "repos/owner/repo/releases/42/assets");
            return JSON.stringify(Array.from(assets, ([name, bytes]) => bytes === null
                ? { name, id: 17, state: "starter", size: 0 } : {
                name, state: "uploaded", digest: "sha256:" + digest(bytes)
            }));
        }
        assert.equal(command, "release");
        assert.equal(tag, "v2.1.4");
        switch (action) {
            case "view":
                if (!release) throw Error("release not found");
                return JSON.stringify(release);
            case "create":
                assert.ok(!release && args.includes("--verify-tag") && args.includes("--draft"));
                release = { databaseId: 42, isDraft: true };
                break;
            case "upload": {
                const name = basename(args[0]);
                if (name !== sums) assert.ok(!assets.has(name) && !args.includes("--clobber"));
                if (assets.has(name)) assert.ok(args.includes("--clobber"));
                assets.set(name, readFileSync(args[0]));
                break;
            }
            case "edit":
                assert.ok(assets.has(sums));
                if (release.isDraft) assert.ok(args.includes("--draft=false"));
                release.isDraft = false;
                edits.push(args.find(arg => arg.startsWith("--latest")));
                break;
            default: assert.fail("Unexpected release operation " + action);
        }
    }
    return {
        assets, edits,
        send(platform, name, contents = name) {
            writeFileSync(join(dir, name), contents);
            publish({ ...env, PLATFORM: platform }, gh, dir);
        },
        check(...names) {
            assert.equal(assets.get(sums).toString(), names.map(name => digest(name) + "  " + name + "\n").join(""));
        }
    };
}

test("publish each passing platform, promoting only when the web app arrives", t => {
    const { send, edits, check } = fixture(t);
    send("win-x64", win);
    check(win);
    assert.deepEqual(edits, ["--latest=false"]);
    send("browser", web);
    check(win, web);
    send("osx-arm64", mac);
    check(win, mac, web);
    assert.deepEqual(edits, ["--latest=false", "--latest"]);
});

test("retry repairs checksums without replacing an installer", t => {
    const { send, assets, check } = fixture(t);
    send("win-x64", win);
    assets.set(sums, "stale");
    send("win-x64", win, "rebuilt installer");
    assert.equal(assets.get(win).toString(), win);
    check(win);
});

test("a historical browser build cannot take over latest", t => {
    const { send, edits, check } = fixture(t, "newer");
    send("browser", web);
    check(web);
    assert.deepEqual(edits, ["--latest=false"]);
});

test("interrupted Mac upload does not block other platforms or its own retry", t => {
    const { send, assets, check, edits } = fixture(t);
    send("browser", web);
    assert.deepEqual(edits, ["--latest=true"]);
    assets.set(mac, null);
    send("win-x64", win);
    check(win, web);
    send("osx-arm64", mac);
    check(win, mac, web);
});

test("reject missing, empty or unrecognized downloads before upload", t => {
    const { send, assets } = fixture(t);
    assert.throws(() => send("win-x64", "wrong.msi"), /ENOENT/);
    assert.throws(() => send("win-x64", win, ""), /Empty download/);
    assert.throws(() => send("unknown", "file"), /Unknown platform/);
    assert.equal(assets.size, 0);
});
