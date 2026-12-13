"""Builds the VPM listing (index.json) and a small landing page from all GitHub releases of this repo."""
import hashlib
import html
import json
import os
import subprocess
import sys
import urllib.parse
import urllib.request

REPO = os.environ.get("GITHUB_REPOSITORY", "OctoMiku01/ProTV-YouTube-Playlist-Sync")
OWNER, NAME = REPO.split("/")
PAGES_URL = f"https://{OWNER.lower()}.github.io/{NAME}"
LISTING_URL = f"{PAGES_URL}/index.json"


def fetch(url):
    with urllib.request.urlopen(url) as response:
        return response.read()


def main(out_dir):
    releases = json.loads(subprocess.check_output(["gh", "api", f"repos/{REPO}/releases", "--paginate"]))
    packages = {}
    for release in releases:
        if release.get("draft"):
            continue
        assets = {a["name"]: a["browser_download_url"] for a in release["assets"]}
        zips = [n for n in assets if n.endswith(".zip")]
        if "package.json" not in assets or not zips:
            print(f"skip {release['tag_name']}: missing package.json or zip")
            continue
        manifest = json.loads(fetch(assets["package.json"]))
        zip_url = assets[zips[0]]
        manifest["url"] = zip_url
        manifest["zipSHA256"] = hashlib.sha256(fetch(zip_url)).hexdigest()
        packages.setdefault(manifest["name"], {"versions": {}})["versions"][manifest["version"]] = manifest
        print(f"added {manifest['name']} {manifest['version']}")

    listing = {
        "name": "ProTV YouTube Playlist Sync",
        "id": f"io.github.{OWNER.lower()}.{NAME.lower()}",
        "url": LISTING_URL,
        "author": OWNER,
        "packages": packages,
    }

    os.makedirs(out_dir, exist_ok=True)
    with open(os.path.join(out_dir, "index.json"), "w", encoding="utf-8") as f:
        json.dump(listing, f, indent=2, ensure_ascii=False)

    add_url = "vcc://vpm/addRepo?url=" + urllib.parse.quote(LISTING_URL, safe="")
    with open(os.path.join(out_dir, "index.html"), "w", encoding="utf-8") as f:
        f.write(f"""<!DOCTYPE html>
<html lang="en">
<head><meta charset="utf-8"><title>{html.escape(listing['name'])}</title>
<style>body{{font-family:system-ui,sans-serif;max-width:40rem;margin:4rem auto;padding:0 1rem;line-height:1.5}}
a.button{{display:inline-block;padding:.6rem 1rem;background:#2f6feb;color:#fff;border-radius:6px;text-decoration:none}}
code{{background:#8882;padding:.1rem .3rem;border-radius:4px}}</style></head>
<body>
<h1>{html.escape(listing['name'])}</h1>
<p>VPM repository for the VRChat Creator Companion.</p>
<p><a class="button" href="{html.escape(add_url)}">Add to VRChat Creator Companion</a></p>
<p>Or add this URL by hand in the Creator Companion under Settings &rarr; Packages &rarr; Add Repository:<br>
<code>{html.escape(LISTING_URL)}</code></p>
<p><a href="https://github.com/{REPO}">Source and documentation on GitHub</a></p>
</body>
</html>
""")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "site")
