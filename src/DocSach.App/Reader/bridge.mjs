// Request/reply messages between this page and the WPF host.

const pending = new Map()
let lastId = 0

window.chrome.webview.addEventListener('message', ({ data }) => {
  const { id, result, error } = data
  const request = pending.get(id)
  if (!request) return
  pending.delete(id)
  if (error) request.reject(new Error(error))
  else request.resolve(result)
})

export const call = (method, params = {}) => new Promise((resolve, reject) => {
  const id = ++lastId
  pending.set(id, { resolve, reject })
  window.chrome.webview.postMessage(JSON.stringify({ id, method, params }))
})
