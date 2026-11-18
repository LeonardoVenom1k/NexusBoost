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
- **Falha segura:** arquivos bloqueados são ignorados; processos são apenas recomendados, nunca encerrados.
- **Sem dependências externas:** a aplicação usa apenas .NET 8 e APIs nativas do Windows.

## Fluxo do Boost

```text
Modo padrão → captura plano atual → ativa alto desempenho
     ↑                                  ↓
     └──────── restaura plano ───── Boost ativo
```

O fechamento da janela passa pelo mesmo fluxo de restauração.

