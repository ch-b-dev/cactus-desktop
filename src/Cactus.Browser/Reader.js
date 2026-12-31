// Finds the article of a page, and shows only its text and pictures. Runs inside the page, so nothing here is trusted
// by the app: it only gets a word back. Called with "check" or "toggle", and with the colors.
(mode, colors) => {
    const key = Symbol.for("cactus-reader");
    if (mode === "toggle" && document[key]) {
        document[key]();
        return "closed";
    }

    const unwanted = /comment|sidebar|footer|related|promo|share|social|newsletter|subscri|advert|cookie|breadcrumb|toolbar|menu|popup/i;
    const unwantedTags = new Set(["NAV", "ASIDE", "FOOTER", "FORM", "BUTTON", "INPUT", "SELECT", "TEXTAREA", "SCRIPT", "STYLE", "NOSCRIPT",
        "TEMPLATE", "IFRAME", "OBJECT", "EMBED", "SVG", "CANVAS", "VIDEO", "AUDIO", "DIALOG"]);
    const kept = new Set(["P", "H1", "H2", "H3", "H4", "H5", "H6", "UL", "OL", "LI", "BLOCKQUOTE", "PRE", "CODE", "EM", "STRONG", "B", "I",
        "FIGURE", "FIGCAPTION", "TABLE", "THEAD", "TBODY", "TR", "TH", "TD", "BR", "HR", "SUP", "SUB", "DL", "DT", "DD"]);

    const isUnwanted = element => {
        if (unwantedTags.has(element.tagName.toUpperCase()) || element.getAttribute("aria-hidden") === "true" || element.hidden) return true;
        // The names of the biggest parts often say something about the whole page
        if (element === document.body || element.tagName === "ARTICLE" || element.tagName === "MAIN") return false;
        return unwanted.test(element.id + " " + (element.getAttribute("class") ?? "") + " " + (element.getAttribute("role") ?? ""));
    };

    const paragraphs = [];
    if (document.body) {
        for (const paragraph of document.body.querySelectorAll("p")) {
            const length = paragraph.textContent.trim().length;
            if (length < 40 || paragraph.offsetHeight === 0) continue;
            let part = paragraph;
            while (part && part !== document.body && !isUnwanted(part)) part = part.parentElement;
            if (part === document.body) paragraphs.push({ paragraph, length });
            if (paragraphs.length >= 2000) break;
        }
    }
    const total = paragraphs.reduce((sum, item) => sum + item.length, 0);
    if (paragraphs.length < 3 || total < 600) return "none";
    if (mode === "check") return "found";

    // The smallest part of the page with nearly all of the text
    let root = document.body;
    for (;;) {
        const next = [...root.children].find(child =>
            paragraphs.reduce((sum, item) => sum + (child !== item.paragraph && child.contains(item.paragraph) ? item.length : 0), 0) >= total * 0.8);
        if (!next) break;
        root = next;
    }

    const isWeb = url => url.protocol === "https:" || url.protocol === "http:";
    const parse = text => {
        try {
            return new URL(text, document.baseURI);
        } catch {
            return null;
        }
    };

    const copyPicture = picture => {
        const source = parse(picture.currentSrc || picture.dataset.src || picture.src);
        if (!source || !(isWeb(source) || source.href.startsWith("data:image/"))) return null;
        // Smaller ones are signs and counters
        const width = picture.naturalWidth || Number(picture.getAttribute("width")) || 0;
        if (width > 0 && width < 80) return null;
        const copy = document.createElement("img");
        copy.src = source.href;
        copy.alt = picture.alt;
        return copy;
    };

    // Only the content comes along: no styles, scripts, events or names
    const copyInto = (target, source) => {
        for (const node of source.childNodes) {
            if (node.nodeType === Node.TEXT_NODE) {
                target.append(node.data);
                continue;
            }
            if (node.nodeType !== Node.ELEMENT_NODE || isUnwanted(node)) continue;
            if (node instanceof HTMLImageElement) {
                const picture = copyPicture(node);
                if (picture) target.append(picture);
                continue;
            }
            if (node instanceof HTMLHeadingElement && node.tagName === "H1" && node.textContent.trim() === title) continue;
            let copy = target;
            if (kept.has(node.tagName)) {
                copy = document.createElement(node.tagName);
            } else if (node instanceof HTMLAnchorElement) {
                const link = parse(node.getAttribute("href") ?? "");
                const isHere = link && link.hash && link.href.split("#")[0] === location.href.split("#")[0];
                if (link && isWeb(link) && !isHere) {
                    copy = document.createElement("a");
                    copy.href = link.href;
                }
            } else if (target.tagName !== "P" && [...node.childNodes].some(child => child.nodeType === Node.TEXT_NODE && child.data.trim())
                && getComputedStyle(node).display !== "inline") {
                copy = document.createElement("p");
            }
            copyInto(copy, node);
            if (copy !== target && (copy.childNodes.length > 0 || copy.tagName === "BR" || copy.tagName === "HR")) target.append(copy);
        }
    };

    const heading = root.querySelector("h1") ?? document.querySelector("h1");
    const title = (heading?.textContent.trim() || document.title).slice(0, 300);
    const article = document.createElement("article");
    const top = document.createElement("h1");
    top.textContent = title;
    const info = document.createElement("div");
    info.className = "info";
    const minutes = Math.max(1, Math.round(root.textContent.trim().split(/\s+/).length / 220));
    info.textContent = `${location.hostname.replace(/^www\./, "")} · ${minutes} min`;
    article.append(top, info);
    copyInto(article, root);

    const host = document.createElement("div");
    host.tabIndex = -1;
    // Closed, so the styles and scripts of the page stay out
    const shadow = host.attachShadow({ mode: "closed" });
    const style = new CSSStyleSheet();
    style.replaceSync(`
        :host { all: initial !important; position: fixed !important; inset: 0 !important; z-index: 2147483647 !important; display: block !important;
            overflow: auto !important; overscroll-behavior: contain !important; outline: none !important;
            background: ${colors.background} !important; color: ${colors.text} !important; color-scheme: ${colors.scheme} !important; }
        article { max-width: 680px; margin: 0 auto; padding: 56px 24px 96px; font: 19px/1.7 Georgia, "Times New Roman", serif; overflow-wrap: break-word; }
        h1, h2, h3, h4, h5, h6, .info { font-family: "Segoe UI", system-ui, sans-serif; line-height: 1.3; }
        h1 { font-size: 34px; margin: 0 0 12px; }
        h2 { font-size: 26px; margin: 1.6em 0 0.5em; }
        h3, h4, h5, h6 { font-size: 21px; margin: 1.5em 0 0.5em; }
        .info { font-size: 14px; color: ${colors.quiet}; margin-bottom: 36px; }
        a { color: ${colors.accent}; }
        img { display: block; max-width: 100%; height: auto; margin: 28px auto; border-radius: 10px; }
        figure { margin: 28px 0; }
        figcaption { font-size: 15px; color: ${colors.quiet}; text-align: center; }
        figure img { margin: 0 auto 10px; }
        blockquote { margin: 24px 0; padding-left: 20px; border-left: 3px solid ${colors.accent}; }
        pre { overflow: auto; padding: 16px; border-radius: 10px; background: ${colors.field}; line-height: 1.5; }
        code, pre { font-family: Consolas, monospace; font-size: 16px; }
        table { border-collapse: collapse; display: block; overflow: auto; font-size: 16px; }
        td, th { border: 1px solid ${colors.field}; padding: 6px 10px; text-align: start; }`);
    shadow.adoptedStyleSheets = [style];
    shadow.append(article);
    article.dir = getComputedStyle(root).direction;

    const page = document.documentElement;
    const overflow = page.style.overflow;
    const close = () => {
        host.remove();
        page.style.overflow = overflow;
        delete document[key];
        removeEventListener("keydown", onKey, true);
        removeEventListener("popstate", close);
    };
    const onKey = event => {
        if (event.key !== "Escape") return;
        event.stopImmediatePropagation();
        close();
    };
    addEventListener("keydown", onKey, true);
    addEventListener("popstate", close);
    document[key] = close;
    page.style.overflow = "hidden";
    page.append(host);
    host.focus({ preventScroll: true });
    return "opened";
}
