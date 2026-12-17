function Pandoc(doc)
  local slides = pandoc.List()
  local content = pandoc.List()

  local function finish_slide()
    if #content > 0 then
      slides:insert(pandoc.Div(content, pandoc.Attr('', {'slide'})))
      content = pandoc.List()
    end
  end

  for _, block in ipairs(doc.blocks) do
    if block.t == 'Header' and block.level == 1 then
      finish_slide()
    end
    content:insert(block)
  end

  finish_slide()
  return pandoc.Pandoc(slides, doc.meta)
end