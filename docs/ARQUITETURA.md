# Arquitetura

## Organização

```text
src/NexusBoost/
├── Assets/       Identidade visual e ícone
├── Models/       Estado reversível e resultados
├── Services/     Monitoramento, Boost, limpeza e recomendações
├── Styles/       Tema visual compartilhado
└── Views/        Janela principal e interação
```

## Princípios

- **Reversibilidade:** o `BoostService` lê o plano ativo antes de qualquer alteração e o restaura ao desligar.
- **Menor privilégio:** a interface funciona sem elevação; operações recusadas pelo Windows são reportadas.
- **Limites explícitos:** a limpeza atua somente na pasta temporária do usuário e exige confirmação.
- **Falha segura:** arquivos bloqueados são ignorados; processos recebem solicitação normal de fechamento e nunca são finalizados à força.
- **Perfis isolados:** cada jogo mantém sua própria lista de aplicativos opcionais.
- **Diagnóstico antes da alteração:** energia, armazenamento, RAM, HAGS e inicialização são avaliados sem mudança automática.
- **Atualização recuperável:** a versão atual vira backup temporário até a nova versão ser instalada com sucesso.
- **Overlay não invasivo:** a janela superior não injeta código no jogo, não recebe foco e não captura cliques.
- **Notificações consistentes:** avisos usam um som incorporado e caixas sem áudio padrão do Windows.

## Fluxo do Boost

```text
Modo padrão → captura plano atual → ativa alto desempenho
     ↑                                  ↓
     └──────── restaura plano ───── Boost ativo
```

Fechar ou minimizar envia o aplicativo para a bandeja. A restauração acontece ao desativar o Boost ou escolher **Sair do NexusBoost**.

## Canal de atualização

O endereço oficial é `LeonardoVenom1k/NexusBoost`. O aplicativo consulta o Release mais recente, escolhe o executável versionado, valida SHA-256 quando o GitHub fornece o digest e mantém o binário anterior até a substituição terminar.

