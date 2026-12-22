import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

const sha256 = bytes => "sha256:" + createHash("sha256").update(bytes).digest("hex");

// The publish workflow serializes these updates across all platforms and versions.
export function publish({ VERSION: version, PLATFORM: platform, GITHUB_SHA: sha, GITHUB_REPOSITORY: repo }, gh, dir = "installers") {
    if (!/^\d+\.\d+\.\d+$/.test(version) || !sha || !repo) throw Error("Missing or invalid release metadata");
    const tag = "v" + version;
    const prefix = "Watt-Studio-" + version + "-";
    const files = {
        "win-x64": prefix + "win-x64.msi",
        "linux-x64": prefix + "linux-x64.deb",
        "osx-arm64": prefix + "osx-arm64.pkg",
        "osx-x64": prefix + "osx-x64.pkg",
        browser: "Watt-Studio.html"
    };
    if (!Object.hasOwn(files, platform)) throw Error("Unknown platform");
    const name = files[platform];
    const file = join(dir, name);
    const bytes = readFileSync(file);
    if (!bytes.length) throw Error("Empty download: " + name);

    const view = () => JSON.parse(gh("release", "view", tag, "--json", "databaseId,isDraft"));
    let release;
    try {
        release = view();
    } catch (err) {
        if (!/release not found|HTTP 404/i.test(err.message)) throw err;
        gh("release", "create", tag, "--verify-tag", "--target", sha, "--draft",
            "--generate-notes", "--title", "Watt-Studio " + version);
        release = view();
    }

    const api = "repos/" + repo;
    const getAssets = () => new Map(JSON.parse(gh("api", api + "/releases/" + release.databaseId + "/assets"))
        .map(asset => [asset.name, asset]));
    let assets = getAssets();
    // An interrupted GitHub upload can leave an empty reservation for its name.
    const pending = assets.get(name);
    if (pending?.state === "starter" && pending.size === 0) {
        gh("api", "--method", "DELETE", api + "/releases/assets/" + pending.id);
        assets.delete(name);
    }
    // A retry may rebuild a signed installer with different bytes. Always keep the
    // published file and derive the manifest from the actual release downloads.
    if (!assets.has(name)) {
        gh("release", "upload", tag, file);
        assets = getAssets();
        if (assets.get(name)?.digest !== sha256(bytes)) throw Error("Upload verification failed for " + name);
    }
    let manifest = "";
    for (const filename of Object.values(files)) {
        const asset = assets.get(filename);
        if (!asset || asset.state === "starter") continue;
        if (asset.state !== "uploaded" || !/^sha256:[a-f0-9]{64}$/.test(asset.digest))
            throw Error("Incomplete asset or missing digest for " + filename);
        manifest += asset.digest.slice(7) + "  " + filename + "\n";
    }
    const sums = "SHA256SUMS.txt";
    if (assets.get(sums)?.digest !== sha256(manifest)) {
        const path = join(dir, sums);
        writeFileSync(path, manifest);
        // Only the derived manifest is replaceable. Retry a transient upload failure.
        try { gh("release", "upload", tag, path, "--clobber"); }
        catch { gh("release", "upload", tag, path, "--clobber"); }
    }

    // Keep /releases/latest/download/Watt-Studio.html usable while other
    // installers arrive, and never promote a delayed historical build.
    const latest = assets.has(files.browser) && gh("api", api + "/git/ref/heads/main", "--jq", ".object.sha").trim() === sha;
    if (release.isDraft) gh("release", "edit", tag, "--draft=false", "--latest=" + latest);
    else if (latest && platform === "browser") gh("release", "edit", tag, "--latest");
    console.log(tag, name, "available with updated checksums");
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
    publish(process.env, (...args) => execFileSync("gh", args, { encoding: "utf8" }));
}
