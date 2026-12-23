// Vietnamese-friendly search: "sach" finds "Sách", while "sách" only
// finds "sách". Case, runs of whitespace and Unicode composition are ignored.

const CLUSTER = /\P{M}\p{M}*/gu
const stripMarks = text => text.replace(/\p{M}/gu, '').replace(/đ/g, 'd')

// Returns the folded text and, for each folded character, the range it came from.
const fold = (text, keepMarks) => {
  let folded = ''
  const starts = []
  const ends = []
  for (const { 0: cluster, index } of text.matchAll(CLUSTER)) {
    let out = cluster.normalize('NFD').toLowerCase()
    if (!keepMarks) out = stripMarks(out)
    if (out === '\u00ad' || out === '\u200b') continue
    if (/^\s/u.test(out)) {
      if (folded.endsWith(' ')) {
        ends[ends.length - 1] = index + cluster.length
        continue
      }
      out = ' '
    }
    for (let i = 0; i < out.length; i++) {
      starts.push(index)
      ends.push(index + cluster.length)
    }
    folded += out
  }
  return { folded, starts, ends }
}

const CONTEXT = 45

export const findMatches = (text, query) => {
  const exact = query.trim().normalize('NFD').toLowerCase().replace(/\s+/gu, ' ')
  if (!exact) return []
  const keepMarks = stripMarks(exact) !== exact
  const { folded, starts, ends } = fold(text, keepMarks)
  const matches = []
  for (let at = folded.indexOf(exact); at >= 0; at = folded.indexOf(exact, at + exact.length)) {
    const last = at + exact.length - 1
    // Do not match "a" inside "á" when marks matter.
    if (starts[last + 1] === starts[last]) continue
    const start = starts[at]
    const end = ends[last]
    const tidy = part => part.replace(/\s+/gu, ' ')
    matches.push({
      start,
      end,
      before: (start > CONTEXT ? '…' : '') + tidy(text.slice(Math.max(0, start - CONTEXT), start)),
      match: tidy(text.slice(start, end)),
      after: tidy(text.slice(end, end + CONTEXT)) + (end + CONTEXT < text.length ? '…' : ''),
    })
  }
  return matches
}

const BLOCKS = new Set(['p', 'div', 'br', 'li', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6', 'td', 'th', 'tr',
  'blockquote', 'section', 'article', 'dt', 'dd', 'pre', 'hr', 'figcaption'])

// Flattens a DOM tree to text and maps offsets in that text back to DOM ranges.
export const textOf = root => {
  const nodes = []
  let text = ''
  const visit = node => {
    if (node.nodeType === Node.TEXT_NODE || node.nodeType === Node.CDATA_SECTION_NODE) {
      nodes.push({ node, start: text.length })
      text += node.data
      return
    }
    const name = node.localName
    if (name === 'script' || name === 'style' || name === 'head') return
    if (BLOCKS.has(name)) text += '\n'
    for (const child of node.childNodes) visit(child)
    if (BLOCKS.has(name) && name !== 'br') text += '\n'
  }
  visit(root)
  const range = (start, end) => {
    const first = nodes.findLast(({ start: s, node }) => s <= start && s + node.length > start)
      ?? nodes.find(({ start: s }) => s >= start)
    const last = nodes.findLast(({ start: s, node }) => s < end && s + node.length > 0)
    const result = root.ownerDocument.createRange()
    result.setStart(first.node, Math.max(0, start - first.start))
    result.setEnd(last.node, Math.min(last.node.length, end - last.start))
    return result
  }
  return { text, range }
}
