// Runs in a hidden browser during an import. It opens the copied book with the same engine as the
// reader, so an import only succeeds when the book can really be read.
import { makeBook } from '/vendor/foliate-js/view.js'

const COVER_WIDTH = 360

// Metadata values may be plain text, a map of languages, or a contributor object.
const plain = value => {
  if (!value) return ''
  if (typeof value === 'string') return value
  if (Array.isArray(value)) return value.map(plain).filter(Boolean).join(', ')
  if (value.name) return plain(value.name)
  return plain(Object.values(value)[0])
}

const toJpeg = canvas => canvas.toDataURL('image/jpeg', 0.85).split(',')[1]

const drawCover = async blob => {
  const url = URL.createObjectURL(blob)
  try {
    const image = new Image()
    image.src = url
    await image.decode()
    const width = Math.min(COVER_WIDTH, image.naturalWidth || COVER_WIDTH)
    const canvas = document.createElement('canvas')
    canvas.width = width
    canvas.height = Math.round(width * (image.naturalHeight || width * 1.5) / (image.naturalWidth || width))
    const context = canvas.getContext('2d')
    context.fillStyle = '#fff'
    context.fillRect(0, 0, canvas.width, canvas.height)
    context.drawImage(image, 0, 0, canvas.width, canvas.height)
    return toJpeg(canvas)
  }
  finally {
    URL.revokeObjectURL(url)
  }
}

const optional = promise => promise.catch(error => { console.warn(error); return null })

const inspectEpub = async blob => {
  const book = await makeBook(new File([blob], 'book.epub'))
  const first = book.sections?.find(section => section.linear !== 'no') ?? book.sections?.[0]
  if (!first || !(await first.createDocument())?.documentElement) throw new Error('No readable section')
  const cover = await optional(Promise.resolve(book.getCover?.()))
  return {
    title: plain(book.metadata?.title),
    author: plain(book.metadata?.author),
    cover: cover ? await optional(drawCover(cover)) : null,
  }
}

const inspect = async () => {
  const params = new URLSearchParams(location.search)
  try {
    const response = await fetch(params.get('url'))
    if (!response.ok) throw new Error(`HTTP ${response.status}`)
    const blob = await response.blob()
    return await inspectEpub(blob)
  }
  catch (error) {
    console.error(error)
    return { error: 'Không mở được sách. Tệp có thể bị hỏng hoặc không đúng định dạng.' }
  }
}

window.chrome.webview.postMessage(JSON.stringify(await inspect()))
