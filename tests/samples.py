from reportlab.pdfgen import canvas
from docx import Document
from zipfile import ZipFile
from pathlib import Path
folder=Path(__file__).resolve().parent.parent/'.tools'
folder.mkdir(exist_ok=True)
text='The clouds are clearing.'
pdf=canvas.Canvas(str(folder/'sample.pdf'),pagesize=(612,792))
pdf.setFont('Helvetica',26)
pdf.drawString(65,680,text)
pdf.save()
doc=Document();doc.add_paragraph(text);doc.save(folder/'sample.docx')
with ZipFile(folder/'sample.epub','w') as z:
    z.writestr('mimetype','application/epub+zip')
    z.writestr('content/chapter.xhtml',f'<html xmlns="http://www.w3.org/1999/xhtml"><body><p>{text}</p></body></html>')
