import { useEffect, useState } from 'react'
import { Image, Skeleton, UnstyledButton } from '@mantine/core'
import { IconPhotoOff } from '@tabler/icons-react'
import { useApi } from '../api/ApiProvider'

/** An image behind authentication (document / damage photos): fetched with the token, shown from an object URL. */
export function AuthImage({ path, alt, w, h, onOpen }: { path: string; alt: string; w?: number | string; h?: number | string; onOpen?(url: string): void }) {
  const api = useApi()
  const [url, setUrl] = useState<string | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let objectUrl: string | null = null
    let cancelled = false
    api
      .download(path)
      .then(({ blob }) => {
        if (cancelled) return
        objectUrl = URL.createObjectURL(blob)
        setUrl(objectUrl)
      })
      .catch(() => !cancelled && setFailed(true))
    return () => {
      cancelled = true
      if (objectUrl) URL.revokeObjectURL(objectUrl)
    }
  }, [api, path])

  if (failed) return <IconPhotoOff size={32} color="var(--mantine-color-gray-5)" aria-label={alt} />
  if (!url) return <Skeleton w={w ?? 160} h={h ?? 110} />
  const image = <Image src={url} alt={alt} w={w} h={h} fit="cover" radius="sm" />
  return onOpen ? <UnstyledButton onClick={() => onOpen(url)}>{image}</UnstyledButton> : image
}
