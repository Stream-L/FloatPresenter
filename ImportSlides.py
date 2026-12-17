import sys
from pathlib import Path
from xml.etree import ElementTree as ET

import fitz


def import_pages(source, output):
    manifest = ET.Element("pages")
    with fitz.open(source) as pdf:
        if pdf.needs_pass:
            raise ValueError("请先在 PDF 阅读器中解锁并保存一份副本。")
        for index, page in enumerate(pdf):
            bounds = page.rect
            filename = f"{index + 1:05}.png"
            zoom = 2048 / max(bounds.width, bounds.height)
            page.get_pixmap(matrix=fitz.Matrix(zoom, zoom), alpha=False).save(output / filename)
            entry = ET.SubElement(manifest, "page", file=filename)
            for x0, y0, x1, y1, text, block, line, _ in page.get_text("words", sort=True):
                word = (fitz.Rect(x0, y0, x1, y1) * page.rotation_matrix) & bounds
                if not word.is_empty:
                    ET.SubElement(entry, "word", {
                        "x": str((word.x0 - bounds.x0) / bounds.width),
                        "y": str((word.y0 - bounds.y0) / bounds.height),
                        "width": str(word.width / bounds.width),
                        "height": str(word.height / bounds.height),
                        "line": f"{block}:{line}",
                    }).text = text
            for link in page.get_links():
                kind = link["kind"]
                if kind == fitz.LINK_URI and link.get("uri", "").lower().startswith(("http://", "https://")):
                    destination = {"url": link["uri"]}
                elif kind == fitz.LINK_GOTO and 0 <= link.get("page", -1) < len(pdf):
                    destination = {"page": str(link["page"])}
                else:
                    continue
                rect = link["from"] & bounds
                if rect.is_empty:
                    continue
                ET.SubElement(entry, "link", {
                    "x": str((rect.x0 - bounds.x0) / bounds.width),
                    "y": str((rect.y0 - bounds.y0) / bounds.height),
                    "width": str(rect.width / bounds.width),
                    "height": str(rect.height / bounds.height),
                    **destination,
                })
    ET.ElementTree(manifest).write(output / "pages.xml", encoding="utf-8", xml_declaration=True)


if __name__ == "__main__":
    try:
        import_pages(Path(sys.argv[1]), Path(sys.argv[2]))
    except Exception as error:
        print(error, file=sys.stderr)
        raise SystemExit(1)