import { call } from '/bridge.mjs'
import { EpubView, PAGE_COLORS } from '/epub-view.mjs'

const $ = id => document.getElementById(id)
const COLORS = [['Vàng', '#f5c518'], ['Xanh lá', '#57b65f'], ['Xanh dương', '#4d9de0'], ['Hồng', '#e86a92']]
const DEFAULTS = { fontSize: 110, fontFamily: '', lineHeight: '1.7', margin: 'normal', background: 'auto', color: COLORS[0][1] }

let view
let settings = { ...DEFAULTS }
let annotations = []
let openPanel = null
let pendingMark = null // a new selection, or an existing highlight that was clicked
let editing = null // what the note editor will save
let searchRun = null

// ---- Small helpers

const element = (tag, props = {}, ...children) => {
  const node = Object.assign(document.createElement(tag), props)
  node.append(...children)
  return node
}

let toastTimer
const toast = (text, action, run) => {
  const [label, button] = $('toast').children
  label.textContent = text
  button.hidden = !action
  button.textContent = action ?? ''
  button.onclick = () => { $('toast').hidden = true; run() }
  $('toast').hidden = false
  clearTimeout(toastTimer)
  toastTimer = setTimeout(() => $('toast').hidden = true, action ? 8000 : 4000)
}

// Runs an action and reports a failure instead of losing it.
const attempt = action => async (...args) => {
  try {
    return await action(...args)
  }
  catch (error) {
    console.error(error)
    toast(error.message)
  }
}

const place = (popup, rect) => {
  popup.hidden = false
  const { width, height } = popup.getBoundingClientRect()
  const left = Math.min(innerWidth - width - 8, Math.max(8, rect.x + rect.width / 2 - width / 2))
  const above = rect.y - height - 8
  const top = above > 52 ? above : Math.min(innerHeight - height - 8, rect.bottom + 8)
  popup.style.left = `${left}px`
  popup.style.top = `${top}px`
}

const percent = value => `${Math.round(value * 100)}%`

// ---- Reading position

let positionTimer
let unsaved = false

const savePosition = async () => {
  clearTimeout(positionTimer)
  if (!unsaved) return
  unsaved = false
  const { position, progress } = view.current()
  await call('savePosition', { position: JSON.stringify(position), progress })
}

const moved = () => {
  if (!view) return
  unsaved = true
  clearTimeout(positionTimer)
  positionTimer = setTimeout(attempt(savePosition), 250)
  showStatus()
}

const showStatus = () => {
  const { progress, label, tocTarget } = view.current()
  $('percent').textContent = percent(progress)
  $('chapter').textContent = label
  for (const [index, button] of [...$('toc').querySelectorAll('button')].entries())
    button.classList.toggle('current', tocTarget != null && view.toc[index].target === tocTarget)
  const marked = Boolean(bookmarkHere())
  $('bookmark').setAttribute('aria-pressed', marked)
  $('bookmark').title = marked ? 'Bỏ dấu trang (Ctrl+D)' : 'Thêm dấu trang (Ctrl+D)'
}

// ---- Settings

const applySettings = () => {
  document.documentElement.dataset.theme = settings.theme
  const background = settings.background === 'auto' ? (settings.theme === 'dark' ? 'dark' : 'white') : settings.background
  settings.pageColors = PAGE_COLORS[background]
  $('stage').style.setProperty('--page', settings.pageColors.page)
  $('font-size').textContent = `${settings.fontSize}%`
  $('font-family').value = settings.fontFamily
  for (const group of document.querySelectorAll('[data-setting]'))
    for (const button of group.children)
      button.setAttribute('aria-pressed', button.dataset.value === settings[group.dataset.setting])
  view?.applySettings(settings)
}

const changeSetting = attempt(async (name, value) => {
  settings[name] = value
  applySettings()
  if (name === 'theme') return call('setTheme', { theme: value })
  const { theme, pageColors, ...stored } = settings
  await call('saveSettings', { settings: stored })
})

const changeFontSize = step => changeSetting('fontSize', Math.min(250, Math.max(60, step ? settings.fontSize + step * 10 : DEFAULTS.fontSize)))

// ---- Panels

const showPanel = name => {
  if (openPanel === 'search') view.clearMatch()
  openPanel = openPanel === name ? null : name
  $('panel').hidden = !openPanel
  for (const [id, button] of [['toc', 'show-toc'], ['search', 'show-search'], ['notes', 'show-notes']]) {
    $(`${id}-panel`).hidden = openPanel !== id
    $(button).classList.toggle('on', openPanel === id)
  }
  if (openPanel === 'search') {
    $('search-input').focus()
    $('search-input').select()
  }
  else if (openPanel === 'toc') {
    const current = $('toc').querySelector('.current') ?? $('toc').querySelector('button')
    current?.scrollIntoView({ block: 'center' })
    current?.focus()
  }
  else if (!openPanel) view.focus()
}

const closePopups = () => {
  $('settings').hidden = true
  $('mark-popup').hidden = true
  pendingMark = null
}

const renderToc = () => {
  $('toc').replaceChildren(...view.toc.map(item => {
    const button = element('button', { textContent: item.label, disabled: !item.target })
    button.style.paddingLeft = `${8 + item.level * 16}px`
    button.onclick = attempt(() => view.goTo(item.target))
    return button
  }))
  if (!view.toc.length) $('toc').append(element('p', { className: 'muted', textContent: 'Sách này không có mục lục.' }))
}

// ---- Search

const search = attempt(async () => {
  const query = $('search-input').value.trim()
  searchRun?.abort()
  view.clearMatch()
  $('search-results').replaceChildren()
  $('search-status').textContent = ''
  if (!query) return
  const run = searchRun = new AbortController()
  $('search-status').textContent = 'Đang tìm…'
  let count = 0
  for await (const { label, matches } of view.search(query, run.signal)) {
    if (run.signal.aborted) return
    count += matches.length
    $('search-results').append(element('div', { className: 'group', textContent: label }),
      ...matches.map(({ before, match, after, target }) => {
        const go = element('button', { className: 'go' }, before, element('mark', { textContent: match }), after)
        go.onclick = attempt(() => view.showMatch(target))
        return element('div', { className: 'entry' }, go)
      }))
    $('search-status').textContent = `Đang tìm… ${count} kết quả`
  }
  if (run.signal.aborted) return
  $('search-status').textContent = count ? `${count} kết quả`
    : 'Không tìm thấy kết quả.'
})

// ---- Bookmarks, highlights and notes

const bookmarkHere = () => annotations.find(a => a.kind === 'bookmark' && view.isOnScreen(a.anchor))

const add = async params => {
  const created = await call('addAnnotation', params)
  annotations.push(created)
  if (created.kind === 'highlight') view.setMark(created)
  annotationsChanged()
  return created
}

const remove = async annotation => {
  await call('deleteAnnotation', { id: annotation.id })
  annotations = annotations.filter(a => a !== annotation)
  view.removeMark(annotation.id)
  annotationsChanged()
}

const update = async (annotation, changes) => {
  const next = { note: annotation.note, color: annotation.color, ...changes }
  await call('updateAnnotation', { id: annotation.id, ...next })
  Object.assign(annotation, next)
  if (annotation.kind === 'highlight') view.setMark(annotation)
  annotationsChanged()
}

const toggleBookmark = attempt(async () => {
  const existing = bookmarkHere()
  if (existing) {
    await remove(existing)
    toast('Đã bỏ dấu trang.')
    return
  }
  const { anchor, label } = view.current()
  if (!anchor) return
  await add({ kind: 'bookmark', anchor, label })
  toast('Đã thêm dấu trang.')
})

const annotationsChanged = () => {
  showStatus()
  const filter = $('notes-filter').value
  const names = { bookmark: 'Dấu trang', highlight: 'Tô màu', note: 'Ghi chú' }
  const shown = annotations
    .filter(a => filter === 'all' || (filter === 'note' ? a.note : a.kind === filter))
    .sort((a, b) => view.compare(a.anchor, b.anchor))
  $('notes-list').replaceChildren(...shown.map(annotation => {
    const { kind, label, text, note, color } = annotation
    const go = element('button', { className: 'go' },
      element('span', { className: 'meta', textContent: [names[kind], label].filter(Boolean).join(' · ') }))
    if (text) {
      const quote = element('span', { className: 'quote', textContent: text })
      quote.style.setProperty('--mark', color)
      go.append(quote)
    }
    if (note) go.append(element('span', { className: 'note', textContent: note }))
    go.onclick = attempt(() => view.goTo(annotation.anchor))
    const tools = element('span', { className: 'tools' })
    if (kind !== 'bookmark') tools.append(element('button', {
      textContent: note ? 'Sửa' : 'Ghi chú',
      onclick: e => editNote({ annotation }, e.target.getBoundingClientRect()),
    }))
    tools.append(element('button', {
      textContent: 'Xóa',
      onclick: attempt(async () => {
        await remove(annotation)
        // Deleting by mistake is easy here, so the item can be put back.
        toast('Đã xóa.', 'Hoàn tác', attempt(() => add(annotation)))
      }),
    }))
    return element('div', { className: 'entry' }, go, tools)
  }))
  if (!shown.length) $('notes-list').append(element('p', { className: 'muted', textContent: 'Chưa có mục nào.' }))
}

const showMarkPopup = (mark, rect) => {
  closePopups()
  pendingMark = { ...mark, rect }
  const current = mark.annotation?.color
  for (const button of $('colors').children) button.classList.toggle('on', button.dataset.color === current)
  $('mark-delete').hidden = !mark.annotation
  $('mark-note').textContent = mark.annotation?.note ? 'Sửa ghi chú' : 'Ghi chú'
  place($('mark-popup'), rect)
}

// Turns the current selection into a highlight, or returns the one that is already there.
const highlight = async ({ selection, annotation }, color) => {
  if (annotation) {
    if (annotation.color !== color) await update(annotation, { color })
    return annotation
  }
  const same = annotations.find(a => a.kind === 'highlight' && a.anchor === selection.anchor)
  view.clearSelection()
  if (same) {
    await update(same, { color })
    return same
  }
  const { label } = view.current()
  return add({ kind: 'highlight', anchor: selection.anchor, color, text: selection.text, label })
}

const editNote = (target, rect) => {
  $('mark-popup').hidden = true
  editing = target
  const { annotation, selection } = target
  $('note-text').value = annotation?.note ?? ''
  $('note-quote').textContent = annotation?.text ?? selection?.text ?? ''
  place($('note-editor'), rect)
  $('note-text').focus()
}

const closeEditor = () => {
  $('note-editor').hidden = true
  editing = null
}

const saveNote = attempt(async () => {
  const note = $('note-text').value.trim()
  const target = editing
  if (!target) return
  if (target.annotation) {
    if (!note && target.annotation.kind === 'note') await remove(target.annotation)
    else await update(target.annotation, { note })
  }
  else if (note) {
    if (target.selection) await update(await highlight(target, settings.color), { note })
    else await add({ kind: 'note', note, anchor: target.anchor, label: target.label })
  }
  closeEditor()
})

// ---- Input

const goHome = attempt(async () => {
  await savePosition()
  await call('close')
})

const editable = target => target.closest?.('input, textarea, select')

const keydown = event => {
  const { key, ctrlKey, shiftKey, altKey, target } = event
  if (altKey || !view) return
  const run = action => { event.preventDefault(); attempt(action)() }
  if (ctrlKey) {
    const actions = {
      f: () => { if (openPanel !== 'search') showPanel('search'); else $('search-input').focus() },
      t: () => showPanel('toc'),
      b: () => showPanel('notes'),
      d: toggleBookmark,
      w: goHome,
      '=': () => changeFontSize(1),
      '+': () => changeFontSize(1),
      '-': () => changeFontSize(-1),
      0: () => changeFontSize(0),
      PageDown: () => view.nextChapter(),
      PageUp: () => view.prevChapter(),
    }
    const action = actions[key.length === 1 ? key.toLowerCase() : key]
    if (action) run(action)
    return
  }
  if (key === 'Escape') {
    if (editing) closeEditor()
    else if (!$('settings').hidden || !$('mark-popup').hidden) closePopups()
    else if (openPanel) showPanel(openPanel)
    return
  }
  if (shiftKey || editable(target)) return
  if (key === 'ArrowRight' || key === 'PageDown') run(() => view.next())
  else if (key === 'ArrowLeft' || key === 'PageUp') run(() => view.prev())
  else if (key === ' ' && !target.closest?.('button')) run(() => view.next())
}

let wheelAt = 0
const wheel = event => {
  if (event.ctrlKey) {
    event.preventDefault()
    if (event.timeStamp - wheelAt < 80) return
    wheelAt = event.timeStamp
    const step = event.deltaY < 0 ? 1 : -1
    changeFontSize(step)
    return
  }
  if (event.timeStamp - wheelAt < 250 || Math.abs(event.deltaY) < 10) return
  wheelAt = event.timeStamp
  attempt(() => event.deltaY > 0 ? view.next() : view.prev())()
}

const events = {
  moved,
  keydown,
  wheel,
  pointerdown: closePopups,
  selected: selection => { if (!editing) showMarkPopup({ selection }, selection.rect) },
  markClicked: (id, rect) => {
    const annotation = annotations.find(a => a.id === id)
    if (annotation && !editing) showMarkPopup({ annotation }, rect)
  },
  linkClicked: url => {
    if (/^https?:/i.test(url)) toast(`Liên kết web: ${url}`, 'Mở trong trình duyệt', attempt(() => call('openLink', { url })))
    else toast('Không mở được loại liên kết này.')
  },
}

const bindControls = () => {
  $('close').onclick = goHome
  $('show-toc').onclick = () => showPanel('toc')
  $('show-search').onclick = () => showPanel('search')
  $('show-notes').onclick = () => showPanel('notes')
  $('bookmark').onclick = toggleBookmark
  $('prev').onclick = attempt(() => view.prev())
  $('next').onclick = attempt(() => view.next())
  $('show-settings').onclick = () => {
    const open = $('settings').hidden
    closePopups()
    $('settings').hidden = !open
  }
  for (const group of document.querySelectorAll('[data-setting]'))
    for (const button of group.children) button.onclick = () => changeSetting(group.dataset.setting, button.dataset.value)
  $('font-smaller').onclick = () => changeFontSize(-1)
  $('font-larger').onclick = () => changeFontSize(1)
  $('font-family').onchange = e => changeSetting('fontFamily', e.target.value)
  $('search-form').onsubmit = e => { e.preventDefault(); search() }
  $('search-input').addEventListener('search', () => { if (!$('search-input').value) search() })
  $('notes-filter').onchange = annotationsChanged
  $('add-note').onclick = e => {
    const { anchor, label } = view.current()
    if (anchor) editNote({ anchor, label }, e.target.getBoundingClientRect())
  }
  $('colors').append(...COLORS.map(([name, color]) => {
    const button = element('button', { title: name, ariaLabel: `Tô màu ${name.toLowerCase()}` }, element('i'))
    button.dataset.color = color
    button.style.setProperty('--mark', color)
    button.onclick = attempt(async () => {
      const mark = pendingMark
      closePopups()
      await highlight(mark, color)
      if (settings.color !== color) await changeSetting('color', color)
    })
    return button
  }))
  $('mark-note').onclick = () => {
    const mark = pendingMark
    pendingMark = null
    editNote(mark, mark.rect)
  }
  $('mark-copy').onclick = attempt(async () => {
    const { selection, annotation } = pendingMark
    closePopups()
    await navigator.clipboard.writeText(selection?.text ?? annotation.text)
    toast('Đã sao chép.')
  })
  $('mark-delete').onclick = attempt(async () => {
    const { annotation } = pendingMark
    closePopups()
    await remove(annotation)
    toast(annotation.note ? 'Đã xóa đoạn tô màu và ghi chú.' : 'Đã bỏ tô màu.', 'Hoàn tác', attempt(() => add(annotation)))
  })
  $('note-editor').onsubmit = e => { e.preventDefault(); saveNote() }
  $('note-cancel').onclick = closeEditor
  $('note-text').addEventListener('keydown', e => { if (e.ctrlKey && e.key === 'Enter') { e.preventDefault(); saveNote() } })
  document.addEventListener('keydown', keydown)
  document.addEventListener('pointerdown', e => {
    if (!e.target.closest('.popup, #show-settings')) closePopups()
  })
  $('stage').addEventListener('wheel', wheel, { passive: false })
}

const start = async () => {
  const book = await call('open')
  annotations = book.annotations
  settings = { ...DEFAULTS, ...book.settings, theme: book.theme }
  $('title').textContent = document.title = book.author ? `${book.title} — ${book.author}` : book.title
  $('close').onclick = goHome
  applySettings()

  const host = $('book')
  host.hidden = false
  const opening = new EpubView(host, events)
  for (const mark of annotations) if (mark.kind === 'highlight') opening.preload(mark)
  let position = null
  try {
    position = JSON.parse(book.position)
  }
  catch {
    // A damaged position only means starting from the beginning.
  }
  try {
    const response = await fetch(book.url)
    if (!response.ok) throw new Error(`HTTP ${response.status}`)
    await opening.open(await response.blob(), position, settings)
  }
  catch (error) {
    console.error(error)
    $('message').textContent = 'Không mở được sách. Tệp có thể bị hỏng hoặc đã bị xóa khỏi thư mục dữ liệu.'
    return
  }
  view = opening
  if (view.fixedLayout) document.body.dataset.fixed = ''
  bindControls()
  renderToc()
  annotationsChanged()
  moved()
  $('message').hidden = true
  document.body.dataset.ready = ''
  view.focus()
}

// The host calls this before the window closes.
globalThis.flushReader = async () => { if (view) await savePosition().catch(() => {}) }

start().catch(error => { $('message').textContent = error.message })
