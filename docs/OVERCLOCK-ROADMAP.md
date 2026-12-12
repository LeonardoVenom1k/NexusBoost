# Avaliação de overclock

## Decisão para a versão 1.9.5

O NexusBoost não altera frequência, tensão, limite de potência ou curva de ventoinha. Essas operações dependem do modelo exato do processador, placa-mãe, BIOS, placa de vídeo, refrigeração e ferramentas do fabricante. Um perfil genérico não seria seguro.

## Arquitetura possível no futuro

Uma implementação responsável precisaria cumprir todas as etapas abaixo:

1. Identificar hardware, firmware, refrigeração e recursos desbloqueados.
2. Usar somente interfaces oficiais, como AMD Ryzen Master, Intel XTU ou APIs documentadas do fabricante da GPU.
3. Criar um perfil conservador separado para cada dispositivo compatível.
4. Executar teste de estabilidade e interromper em caso de erro, travamento ou temperatura excessiva.
5. Restaurar os valores originais após falha, reinicialização inesperada ou limite térmico.
6. Exigir aceite explícito do usuário e explicar impacto em garantia, consumo e vida útil.

## Primeira etapa recomendada

Antes de controlar clocks, o NexusBoost pode oferecer uma tela somente de leitura com compatibilidade, frequência atual, temperatura, potência disponível e ocorrência de throttling. Essa etapa fornece informação útil sem expor o computador a mudanças de tensão ou frequência.
