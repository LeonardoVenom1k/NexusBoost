from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter
from docx import Document
from docx.shared import Inches, Pt, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.enum.section import WD_SECTION
from docx.oxml import OxmlElement
from docx.oxml.ns import qn

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "docs" / "NexusBoost Manual do Usuario.docx"
COVER = ROOT / "artifacts" / "manual-cover.png"
LOGO = ROOT / "src" / "NexusBoost" / "Assets" / "nexusboost.png"
RED = "E82746"
DARK = "14161B"
GRAY = "5D626D"
LIGHT = "F3F4F6"

def make_cover():
    COVER.parent.mkdir(parents=True, exist_ok=True)
    w, h = 1600, 1150
    base = Image.new("RGB", (w, h), "#08090C")
    glow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    g = ImageDraw.Draw(glow)
    for r in range(430, 20, -12):
        a = int(65 * (1-r/430))
        g.ellipse((w//2-r, h//2-r, w//2+r, h//2+r), fill=(232,39,70,a))
    glow = glow.filter(ImageFilter.GaussianBlur(42))
    base = Image.alpha_composite(base.convert("RGBA"), glow)
    d = ImageDraw.Draw(base)
    for x in range(-400, 1900, 180):
        d.line((x, 0, x-500, h), fill=(35,38,45,210), width=2)
    d.rectangle((55,55,w-55,h-55), outline=(82,87,98,255), width=3)
    d.rectangle((70,70,w-70,h-70), outline=(232,39,70,90), width=1)
    logo = Image.open(LOGO).convert("RGBA")
    logo.thumbnail((620,620), Image.Resampling.LANCZOS)
    shadow = Image.new("RGBA", logo.size, (0,0,0,0))
    alpha = logo.getchannel("A").filter(ImageFilter.GaussianBlur(28))
    shadow.paste((232,39,70,150), (0,0), alpha)
    lx, ly = (w-logo.width)//2, (h-logo.height)//2
    base.alpha_composite(shadow, (lx, ly+12))
    base.alpha_composite(logo, (lx, ly))
    base.convert("RGB").save(COVER, quality=96)

def shade(cell, fill):
    tcPr = cell._tc.get_or_add_tcPr()
    shd = tcPr.find(qn("w:shd")) or OxmlElement("w:shd")
    shd.set(qn("w:fill"), fill)
    tcPr.append(shd)

def set_cell_margins(cell, top=130, start=150, bottom=130, end=150):
    tc = cell._tc
    tcPr = tc.get_or_add_tcPr()
    tcMar = tcPr.first_child_found_in("w:tcMar") or OxmlElement("w:tcMar")
    for m, v in (("top",top),("start",start),("bottom",bottom),("end",end)):
        node = tcMar.find(qn(f"w:{m}")) or OxmlElement(f"w:{m}")
        node.set(qn("w:w"), str(v)); node.set(qn("w:type"), "dxa"); tcMar.append(node)
    tcPr.append(tcMar)

def add_page_number(paragraph):
    paragraph.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    run = paragraph.add_run("NEXUSBOOST   •   ")
    run.font.size = Pt(8); run.font.color.rgb = RGBColor.from_string(GRAY)
    fld = OxmlElement("w:fldSimple"); fld.set(qn("w:instr"), "PAGE")
    paragraph._p.append(fld)

def set_font(run, name="Aptos", size=11, color="222222", bold=False):
    run.font.name = name; run.font.size = Pt(size); run.font.bold = bold
    run.font.color.rgb = RGBColor.from_string(color)
    run._element.get_or_add_rPr().rFonts.set(qn("w:ascii"), name)
    run._element.get_or_add_rPr().rFonts.set(qn("w:hAnsi"), name)

def add_heading(doc, text, level=1):
    p = doc.add_heading(text, level=level)
    p.paragraph_format.space_before = Pt(16 if level == 1 else 10)
    p.paragraph_format.space_after = Pt(12)
    p.paragraph_format.keep_with_next = True
    for r in p.runs: set_font(r, "Aptos Display", 20 if level == 1 else 14, "000000", True)
    return p

def add_body(doc, text, bold_lead=None):
    p = doc.add_paragraph()
    p.paragraph_format.space_after = Pt(8); p.paragraph_format.line_spacing = 1.15
    if bold_lead:
        set_font(p.add_run(bold_lead), bold=True)
    set_font(p.add_run(text))
    return p

def add_bullets(doc, items):
    for item in items:
        p = doc.add_paragraph(style="List Bullet")
        p.paragraph_format.space_after = Pt(5)
        set_font(p.add_run(item))

def add_table(doc, headers, rows, widths=None):
    table = doc.add_table(rows=1, cols=len(headers))
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = True
    for i, text in enumerate(headers):
        c = table.rows[0].cells[i]; shade(c, DARK); set_cell_margins(c)
        c.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
        p = c.paragraphs[0]; p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        set_font(p.add_run(text), size=9, color="FFFFFF", bold=True)
    for ri, row in enumerate(rows):
        cells = table.add_row().cells
        for i, text in enumerate(row):
            c = cells[i]; set_cell_margins(c); c.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
            shade(c, "FFFFFF" if ri % 2 == 0 else LIGHT)
            set_font(c.paragraphs[0].add_run(text), size=9.5)
    return table

def build():
    make_cover()
    doc = Document()
    sec = doc.sections[0]
    sec.page_width = Inches(8.5); sec.page_height = Inches(11)
    sec.top_margin = Inches(.55); sec.bottom_margin = Inches(.55); sec.left_margin = Inches(.72); sec.right_margin = Inches(.72)
    normal = doc.styles["Normal"]; normal.font.name = "Aptos"; normal.font.size = Pt(11)
    title_style_ppr = doc.styles["Title"]._element.get_or_add_pPr()
    title_style_border = title_style_ppr.find(qn("w:pBdr"))
    if title_style_border is not None: title_style_ppr.remove(title_style_border)

    p = doc.add_paragraph(); p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.add_run().add_picture(str(COVER), width=Inches(7.0), height=Inches(5.05))
    p.paragraph_format.space_after = Pt(22)
    title = doc.add_paragraph(style="Title"); title.alignment = WD_ALIGN_PARAGRAPH.CENTER
    title_ppr = title._p.get_or_add_pPr()
    border = title_ppr.find(qn("w:pBdr"))
    if border is not None: title_ppr.remove(border)
    set_font(title.add_run("Manual do Usuario NexusBoost"), "Aptos Display", 30, "000000", True)
    subtitle = doc.add_paragraph(); subtitle.alignment = WD_ALIGN_PARAGRAPH.CENTER
    set_font(subtitle.add_run("Central de desempenho do computador"), "Aptos Display", 15, RED, True)
    meta = doc.add_paragraph(); meta.alignment = WD_ALIGN_PARAGRAPH.CENTER; meta.paragraph_format.space_before = Pt(20)
    set_font(meta.add_run("Versão 1.9.5, Windows 10 e 11, dezembro de 2026"), size=9, color=GRAY)
    doc.add_page_break()

    add_heading(doc, "Sumário", 1)
    add_body(doc, "Este manual explica como preparar o computador para jogos, restaurar as configurações originais e configurar as automações do NexusBoost.")
    toc = [("1", "Visão geral", "3"), ("2", "Primeiros passos", "3"), ("3", "Dashboard e modo Boost", "4"), ("4", "Ferramentas de manutenção", "5"), ("5", "Inicialização e limpeza programada", "6"), ("6", "Segurança e privacidade", "7"), ("7", "Solução de problemas", "7")]
    add_table(doc, ["Seção", "Conteúdo", "Página"], toc)
    add_heading(doc, "Leitura rápida", 2)
    add_bullets(doc, ["Em Configurações, adicione manualmente o arquivo .exe de cada jogo.", "Use Otimizar Agora antes de iniciar a partida.", "Minimizar ou fechar mantém o NexusBoost e o Boost ativos na bandeja do Windows.", "Use Sair do NexusBoost no ícone próximo ao relógio para restaurar o PC e encerrar."])
    doc.add_page_break()

    add_heading(doc, "1 Visão geral", 1)
    add_body(doc, "O NexusBoost reúne monitoramento e preparação para jogos em uma única tela principal. O Boost combina plano de alto desempenho, Modo de Jogo do Windows, pausa da captura em segundo plano e prioridade alta para o jogo selecionado. O Modo Extremo usa permissões administrativas para aplicar ajustes adicionais do sistema.")
    add_heading(doc, "2 Primeiros passos", 1)
    add_bullets(doc, ["Em Configurações, escolha Adicionar executável e selecione o arquivo .exe do jogo.", "Marque apenas os jogos que devem receber prioridade.", "Selecione Otimizar Agora para ativar o Boost nos jogos selecionados que estiverem abertos.", "Ao terminar, restaure pelo painel ou escolha Sair do NexusBoost no ícone da bandeja."])
    add_heading(doc, "Telas do aplicativo", 2)
    add_table(doc, ["Tela", "Finalidade"], [("Dashboard", "Monitoramento, diagnóstico de gargalo, seleção do jogo e Boost."), ("Desempenho", "Gráficos recentes de CPU, GPU, RAM e temperatura."), ("Ferramentas", "Apps em segundo plano, caches gráficos, rede e informações do PC."), ("Configurações", "Perfis automáticos, proteção térmica, atualizações e preferências.")])
    doc.add_page_break()

    add_heading(doc, "3 Dashboard e modo Boost", 1)
    add_body(doc, "O Dashboard atualiza os indicadores automaticamente. Valores altos não significam necessariamente uma falha: jogos, atualizações e aplicativos abertos podem elevar o uso por alguns instantes.")
    add_table(doc, ["Indicador", "O que representa"], [("CPU", "Percentual de processamento em uso no momento."), ("Memória RAM", "Percentual da memória física atualmente ocupada."), ("Disco", "Percentual utilizado na unidade do Windows."), ("Temperaturas", "Maior leitura disponível dos sensores de CPU e GPU."), ("Tempo ligado", "Tempo desde a última inicialização do computador.")])
    add_heading(doc, "Ativação e restauração", 2)
    add_body(doc, "Ao ativar, o NexusBoost guarda o plano de energia, as configurações de Modo de Jogo e captura e a prioridade do processo selecionado. Depois de aplicar cada ajuste, relê o estado do Windows e mostra no Dashboard somente a quantidade confirmada. Passe o mouse sobre esse estado para consultar a lista. Durante a partida, aplica somente as opções habilitadas. Minimizar ou fechar mantém o Boost ativo. Ao restaurar ou sair, cada valor volta ao estado anterior; se uma etapa isolada falhar, as demais continuam sendo restauradas e o aplicativo informa o item pendente.")
    add_heading(doc, "Modo Extremo", 2)
    add_body(doc, "O Modo Extremo solicita a confirmação do Controle de Conta de Usuário do Windows. Ele ativa o plano Desempenho Máximo, desliga o Power Throttling, prioriza o perfil multimídia de jogos, reduz efeitos visuais, ajusta a resolução do temporizador para 1 ms e pausa temporariamente os serviços SysMain e Windows Search. O Windows pode parecer mais simples e a pesquisa pode ficar limitada enquanto o Boost estiver ativo.")
    add_body(doc, "Use Restaurar padrão antes de desligar ou reiniciar o computador. O NexusBoost mantém um snapshot local das configurações administrativas e o utiliza para reativar serviços, restaurar o plano de energia e devolver os valores anteriores.", "Restauração. ")
    add_body(doc, "O ganho varia conforme processador, placa de vídeo, memória, temperatura, jogo e gargalo atual. O Boost reduz interferências do Windows e prioriza a partida, mas não cria capacidade de hardware nem garante uma quantidade específica de FPS.", "Resultado esperado. ")
    add_body(doc, "O NexusBoost não desliga antivírus, atualizações, serviços essenciais ou recursos de proteção do Windows.", "Proteção do sistema. ")
    add_body(doc, "A opção Reduzir input lag ativa temporariamente a resolução de temporizador de 1 ms e desliga a aceleração do mouse durante o Boost. Os valores anteriores são registrados e restaurados ao desligar.", "Baixa latência. ")
    add_heading(doc, "Gráficos e overlay durante o jogo", 2)
    add_body(doc, "A aba Desempenho mantém até cinco minutos de CPU, GPU, RAM e da maior temperatura disponível. A temperatura consulta os sensores do LibreHardwareMonitor, a leitura ACPI do Windows e a API AMD ADL em equipamentos Radeon compatíveis. Se o firmware ou o driver não expuser um sensor, o campo permanece indisponível em vez de mostrar um valor estimado. Ao detectar o jogo com o Boost ativo, o aviso no canto superior esquerdo desaparece após quatro segundos. F1 mostra ou oculta o monitor durante a partida; a tecla pode ser alterada entre F1 e F12 nas Configurações. O painel não injeta código, não recebe foco e não captura cliques. O FPS conta os quadros publicados pelos eventos ETW do processo selecionado com o PresentMon oficial. Ao abrir, o NexusBoost solicita permissão administrativa uma vez para acessar a captura e os sensores de hardware. Jogos em tela cheia exclusiva podem ocultar janelas externas; use janela sem bordas quando precisar visualizar o painel.")

    add_heading(doc, "4 Ferramentas de manutenção", 1)
    add_heading(doc, "Limpeza inteligente", 2)
    add_body(doc, "A análise procura arquivos na pasta temporária do usuário que não são utilizados há mais de 7 dias. Na limpeza manual, a exclusão só começa depois da confirmação. Arquivos bloqueados ou protegidos são ignorados.")
    add_heading(doc, "Aplicativos em segundo plano", 2)
    add_body(doc, "A ferramenta mostra aplicativos com janela aberta e maior consumo de memória. Selecione os programas desejados e use Fechar. O NexusBoost solicita o fechamento normal da janela e não força processos que não responderem. Use Salvar no jogo para manter uma lista independente para cada jogo selecionado.")
    add_body(doc, "Processos informados na lista protegida nunca são fechados pelo perfil. Os aplicativos efetivamente encerrados são registrados pelo caminho do executável e podem ser reabertos ao restaurar o Boost ou pelo botão Reabrir.")
    add_heading(doc, "Perfil automático e proteção térmica", 2)
    add_body(doc, "Quando a detecção automática estiver ativa, o NexusBoost liga o perfil ao encontrar qualquer jogo compatível. Todos os jogos detectados recebem prioridade alta, inclusive os que abrirem após a ativação. A proteção térmica desliga o Boost ao atingir o limite configurado e bloqueia nova ativação automática até os jogos encerrarem.")
    add_body(doc, "Em Configurações, Adicionar executável permite escolher manualmente um ou mais arquivos .exe, mesmo com os jogos fechados. Selecionar todos marca a lista completa e Remover desmarcados apaga entradas que você não deseja manter. Não existe busca automática: somente os executáveis adicionados e marcados podem receber prioridade, o que impede navegadores, ChatGPT, launchers e auxiliares de serem tratados como jogos. A seleção fica salva no perfil do usuário.", "Executáveis. ")
    add_heading(doc, "Análise do sistema e histórico", 2)
    add_body(doc, "Analisar agora verifica o plano de energia, espaço livre, memória instalada, HAGS e quantidade de itens na inicialização. A análise não altera o Windows. O Dashboard mantém uma janela recente de uso médio de CPU, RAM e pico térmico para ajudar a comparar o comportamento durante a partida.")
    add_heading(doc, "Informações do PC", 2)
    add_body(doc, "A área de informações mostra o nome do computador, Windows instalado, processador, placa de vídeo e quantidade total de memória RAM. As informações são lidas localmente e não são enviadas ao GitHub.")
    add_heading(doc, "Boas práticas", 2)
    add_bullets(doc, ["Feche somente aplicativos que você reconhece.", "Inclua launchers, comunicação e ferramentas importantes na lista protegida.", "Caches gráficos serão recriados pelo driver e podem causar pequenas travadas na primeira partida.", "O diagnóstico de gargalo é uma estimativa baseada em uso e temperatura, não telemetria interna do jogo."])

    add_heading(doc, "5 Inicialização e limpeza programada", 1)
    add_table(doc, ["Configuração", "Comportamento"], [("Plano de alto desempenho", "Evita economia agressiva de energia durante a partida."), ("Modo de Jogo", "Orienta o Windows a priorizar a experiência do jogo."), ("Captura em segundo plano", "É pausada durante o Boost para reduzir trabalho desnecessário."), ("Modo Extremo", "Aplica energia máxima e ajustes administrativos reversíveis."), ("Atualizações", "Consulta o Release mais recente do repositório configurado."), ("Iniciar com o Windows", "Abre o NexusBoost quando o usuário entra na conta."), ("Limpeza programada", "Remove temporários antigos quando o intervalo vencer.")])
    add_heading(doc, "Atualização automática", 2)
    add_body(doc, "O canal oficial LeonardoVenom1k/NexusBoost já vem configurado. O botão Abrir versões acessa a página de Releases. Quando houver uma versão mais recente, o aplicativo baixa o executável, valida o SHA-256 quando disponível, mantém um backup temporário, substitui a versão atual e abre a nova.")
    add_body(doc, "A versão 1.9.5 não executa overclock. Frequência, tensão, potência e ventoinhas permanecem sob controle do hardware, BIOS e ferramentas do fabricante.", "Overclock. ")
    add_body(doc, "Avisos, confirmações, proteção térmica, minimização e ativação do overlay usam o som incorporado do NexusBoost. As caixas são abertas sem o áudio padrão do Windows.", "Notificações. ")
    add_body(doc, "Som das notificações pode ser desligado sem ocultar os avisos. Exibir card durante o jogo controla integralmente o painel do canto superior esquerdo e o atalho F1–F12.", "Preferências visuais. ")
    add_heading(doc, "Diagnóstico de rede e caches", 2)
    add_body(doc, "O teste de rede envia seis consultas para o servidor configurado e informa ping médio, jitter e perda de pacotes. A ferramenta não altera DNS nem promete reduzir a rota da operadora. A limpeza de caches abrange DirectX, NVIDIA e AMD e exige confirmação antes da exclusão.")
    add_body(doc, "A limpeza programada oferece intervalos de 6 a 168 horas. Preferências e datas são gravadas somente no perfil local do usuário.", "Automação. ")
    doc.add_page_break()

    add_heading(doc, "6 Segurança e privacidade", 1)
    add_bullets(doc, ["Nenhum dado é enviado para a internet.", "Nenhuma telemetria própria é coletada.", "Documentos, imagens e arquivos pessoais não são analisados.", "A limpeza permanece restrita à pasta temporária do usuário.", "O NexusBoost não desativa antivírus, firewall ou atualizações.", "O Modo Extremo pausa somente SysMain e Windows Search.", "As configurações alteradas pelo Boost são restauradas ao encerrá-lo."])
    add_heading(doc, "Apoie o projeto", 2)
    add_body(doc, "Contribuições voluntárias ajudam na manutenção e nos próximos projetos. Chave PIX: 35 984250721. A doação é opcional e não desbloqueia recursos.")
    add_heading(doc, "7 Solução de problemas", 1)
    add_table(doc, ["Situação", "Solução"], [("O jogo não aparece", "Adicione o .exe correto, marque-o e mantenha o jogo aberto."), ("O Boost não ativou", "Verifique as permissões e tente novamente; ajustes parciais são desfeitos."), ("O FPS continua capturando", "Confirme que o .exe selecionado renderiza o jogo; alguns anti-cheats bloqueiam eventos ETW."), ("A temperatura está indisponível", "Atualize o driver. Alguns firmwares não expõem sensores ao Windows."), ("O app não iniciou com o Windows", "Desative e ative novamente a opção nas Configurações.")])
    add_heading(doc, "Encerramento seguro", 2)
    doc.add_paragraph("")
    add_body(doc, "Para encerrar completamente, clique com o botão direito no ícone do NexusBoost próximo ao relógio e escolha Sair do NexusBoost. O aplicativo restaura o plano anterior e só então finaliza. Um clique duplo no ícone reabre a janela.")

    for section in doc.sections:
        add_page_number(section.footer.paragraphs[0])
    doc.core_properties.title = "Manual do Usuario NexusBoost"
    doc.core_properties.subject = "Guia de uso e configuracao do NexusBoost"
    doc.core_properties.author = "NexusBoost"
    doc.core_properties.keywords = "NexusBoost, desempenho, jogos, Windows, manual"
    OUT.parent.mkdir(parents=True, exist_ok=True)
    doc.save(OUT)
    print(OUT)

if __name__ == "__main__":
    build()
