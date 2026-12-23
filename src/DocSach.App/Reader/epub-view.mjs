import { makeBook } from '/vendor/foliate-js/view.js'
import * as CFI from '/vendor/foliate-js/epubcfi.js'
import { Overlayer } from '/vendor/foliate-js/overlayer.js'
import { findMatches, textOf } from '/text-search.mjs'

const MARGINS = {
  narrow: { gap: '4%', width: '900px' },
  normal: { gap: '7%', width: '720px' },
  wide: { gap: '14%', width: '600px' },
}
export const PAGE_COLORS = {
  white: { page: '#ffffff', text: '#23221f' },
  sepia: { page: '#f6ecd8', text: '#46382a' },
  dark: { page: '#1f1e1c', text: '#d8d4cc' },
}

// Publishers often set sizes in px or pt, which would ignore the reader's font size.
const scalableFonts = css => css.replace(/(font-size\s*:\s*)(\d*\.?\d+)(px|pt)/gi,
  (_, property, size, unit) => `${property}${size * (unit.toLowerCase() === 'pt' ? 4 / 3 : 1) / 16}rem`)

export class EpubView {
  supportsHighlights = true
  #host
  #view
  #events
  #marks = new Map()
  #hit = null
  #settings
  #toc = []

  constructor(host, events) {
    this.#host = host
    this.#events = events
  }

  async open(blob, position, settings) {
    const view = document.createElement('foliate-view')
    this.#view = view
    this.#host.append(view)
    const book = await makeBook(new File([blob], 'book.epub'))
    if (!book.sections?.length) throw new Error('No sections')
    // One page at a time, also for books that ask for two-page spreads.
    if (book.rendition) book.rendition.spread = 'none'
    await view.open(book)
    this.fixedLayout = view.isFixedLayout
    this.supportsHighlights = !this.fixedLayout

    view.book.transformTarget?.addEventListener('data', ({ detail }) => {
      if (/css|html/.test(detail.type)) detail.data = Promise.resolve(detail.data)
        .then(data => typeof data === 'string' ? scalableFonts(data) : data)
    })
    view.addEventListener('load', e => this.#onLoad(e.detail.doc, e.detail.index))
    view.addEventListener('relocate', e => this.#onRelocate(e.detail))
    view.addEventListener('create-overlay', () => {
      for (const mark of this.#marks.values()) view.addAnnotation({ value: mark.anchor, color: mark.color })
      if (this.#hit) view.addAnnotation({ value: this.#hit, hit: true })
    })
    view.addEventListener('draw-annotation', ({ detail: { draw, annotation } }) => annotation.hit
      ? draw(Overlayer.outline, { color: '#d9480f', width: 2 })
      : draw(Overlayer.highlight, { color: annotation.color }))
    view.addEventListener('show-annotation', ({ detail: { value, range } }) => {
      const mark = [...this.#marks.values()].find(m => m.anchor === value)
      if (mark) this.#events.markClicked(mark.id, this.#screenRect(range))
    })
    view.addEventListener('external-link', e => {
      e.preventDefault()
      this.#events.linkClicked(e.detail.href_)
    })

    this.applySettings(settings)
    this.#toc = this.#flatten(view.book.toc ?? [], 0)
    await view.init({ lastLocation: position?.cfi, showTextStart: false })
    // A stored position that no longer resolves must still show the book.
    if (!view.lastLocation) await view.goTo(0)
  }

  // Registers a stored highlight before the book is shown.
  preload(mark) { this.#marks.set(mark.id, mark) }

  get toc() { return this.#toc }

  applySettings(settings) {
    this.#settings = settings
    const view = this.#view
    view.style.setProperty('--overlayer-highlight-opacity', settings.pageColors === PAGE_COLORS.dark ? '.45' : '.35')
    if (this.fixedLayout) return
    const { gap, width } = MARGINS[settings.margin] ?? MARGINS.normal
    view.renderer.setAttribute('max-column-count', '1')
    view.renderer.setAttribute('gap', gap)
    view.renderer.setAttribute('margin', '40px')
    view.renderer.setAttribute('max-inline-size', width)
    const { page, text } = settings.pageColors
    const recolor = settings.pageColors !== PAGE_COLORS.white
    view.renderer.setStyles(`
      html { font-size: ${settings.fontSize}% !important; background: ${page} !important; color: ${text}; }
      body { background: transparent !important; ${recolor ? `color: ${text} !important;` : ''} }
      ${recolor ? `body *:not(a, a *, img, svg, svg *) { color: inherit !important; background-color: transparent !important; }
      a:any-link, a:any-link * { color: ${settings.pageColors === PAGE_COLORS.dark ? '#e3a27a' : '#8a3f14'} !important; }` : ''}
      ${settings.fontFamily ? `body, body *:not(pre, code, kbd, samp, pre *, svg *) { font-family: ${settings.fontFamily} !important; }` : ''}
      ${settings.lineHeight ? `p, li, dd, dt, blockquote, div, td { line-height: ${settings.lineHeight} !important; }` : ''}
      pre { white-space: pre-wrap !important; }
    `)
  }

  next() { return this.#view.goRight() }
  prev() { return this.#view.goLeft() }
  nextChapter() { return this.#stepChapter(1) }
  prevChapter() { return this.#stepChapter(-1) }
  goTo(target) { return this.#view.goTo(target) }

  // Where the reader is now, as something that can be stored and shown again.
  current() {
    const { cfi, tocItem, fraction = 0 } = this.#view.lastLocation ?? {}
    return {
      anchor: cfi ? CFI.collapse(cfi) : '',
      position: { cfi },
      progress: fraction,
      label: tocItem?.label?.trim() || '',
      tocTarget: tocItem?.href,
    }
  }

  isOnScreen(anchor) {
    const cfi = this.#view.lastLocation?.cfi
    if (!cfi) return false
    return CFI.compare(CFI.collapse(cfi), anchor) <= 0 && CFI.compare(anchor, CFI.collapse(cfi, true)) < 0
  }

  compare(a, b) { return CFI.compare(a, b) }

  setMark(mark) {
    this.#marks.set(mark.id, mark)
    this.#view.addAnnotation({ value: mark.anchor, color: mark.color })
  }

  removeMark(id) {
    const mark = this.#marks.get(id)
    if (!mark) return
    this.#marks.delete(id)
    this.#view.deleteAnnotation({ value: mark.anchor })
  }

  clearSelection() { this.#view.deselect() }

  async * search(query, signal) {
    const { sections } = this.#view.book
    for (const [index, section] of sections.entries()) {
      if (signal.aborted) return
      const doc = await section.createDocument?.()
      if (!doc?.body) continue
      const { text, range } = textOf(doc.body)
      const matches = findMatches(text, query)
      if (matches.length) yield {
        label: this.#view.getProgressOf(index)?.tocItem?.label?.trim() || `Phần ${index + 1}`,
        matches: matches.map(m => ({ ...m, target: this.#view.getCFI(index, range(m.start, m.end)) })),
      }
    }
  }

  async showMatch(target) {
    this.clearMatch()
    this.#hit = target
    await this.#view.goTo(target)
    await this.#view.addAnnotation({ value: target, hit: true })
  }

  clearMatch() {
    const hit = this.#hit
    if (!hit) return
    this.#hit = null
    this.#view.deleteAnnotation({ value: hit })
    // The match may have covered a highlight on exactly the same words.
    for (const mark of this.#marks.values()) if (mark.anchor === hit) this.setMark(mark)
  }

  focus() { this.#view.renderer.focusView?.() }

  #flatten(items, level) {
    return items.flatMap(item => [
      { label: item.label?.trim() || '(Không có tên)', target: item.href, level },
      ...this.#flatten(item.subitems ?? [], level + 1),
    ])
  }

  #stepChapter(step) {
    // Several entries can point into one file, so chapters follow the table of contents when there is one.
    const targets = this.#toc.filter(item => item.target)
    const index = targets.findIndex(item => item.target === this.current().tocTarget)
    const next = targets[index + step]
    if (index >= 0 && next) return this.#view.goTo(next.target)
    if (targets.length && index >= 0) return
    const { renderer } = this.#view
    return step > 0 ? renderer.nextSection?.() : renderer.prevSection?.()
  }

  #screenRect(range) {
    const frame = range.startContainer.ownerDocument.defaultView.frameElement.getBoundingClientRect()
    const rect = [...range.getClientRects()].find(r => r.width > 0) ?? range.getBoundingClientRect()
    return new DOMRect(frame.x + rect.x, frame.y + rect.y, rect.width, rect.height)
  }

  #onLoad(doc, index) {
    doc.addEventListener('keydown', this.#events.keydown)
    doc.addEventListener('wheel', this.#events.wheel, { passive: false })
    doc.addEventListener('pointerdown', this.#events.pointerdown)
    const report = () => setTimeout(() => {
      const selection = doc.getSelection()
      if (!this.supportsHighlights || !selection?.rangeCount || selection.isCollapsed) return
      const text = selection.toString().trim()
      if (!text) return
      const range = selection.getRangeAt(0)
      this.#events.selected({ text, anchor: this.#view.getCFI(index, range), rect: this.#screenRect(range) })
    })
    doc.addEventListener('pointerup', report)
    doc.addEventListener('keyup', e => { if (e.shiftKey || e.key === 'Shift') report() })
  }

  #onRelocate() { this.#events.moved() }
}
