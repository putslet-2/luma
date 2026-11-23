using System.Globalization;
using System.Text.RegularExpressions;

namespace Luma.Nutrition;

/// <summary>A language-neutral explanation step. Clients and the AI Coach render it via <see cref="ExplanationText"/>.</summary>
public sealed record ExplanationItem
{
    public ExplanationItem(string code, params (string Key, object Value)[] parameters)
    {
        Code = code;
        Parameters = parameters.ToDictionary(p => p.Key, p => Convert.ToString(p.Value, CultureInfo.InvariantCulture) ?? "");
    }

    /// <summary>Used when reading stored results back from JSON.</summary>
    [System.Text.Json.Serialization.JsonConstructor]
    public ExplanationItem(string code, IReadOnlyDictionary<string, string> parameters)
    {
        Code = code;
        Parameters = parameters;
    }

    public string Code { get; init; }
    public IReadOnlyDictionary<string, string> Parameters { get; init; }
}

/// <summary>English and Portuguese (Brazil) text for explanation codes. Supportive, non-judgemental wording.</summary>
public static partial class ExplanationText
{
    public static readonly string[] SupportedLanguages = ["en", "pt-BR"];

    private static readonly Dictionary<string, (string En, string Pt)> Templates = new()
    {
        ["input_invalid"] = (
            "Some of the details entered don't look right, so no target was calculated. Please check the highlighted fields.",
            "Alguns dados informados não parecem corretos, por isso nenhuma meta foi calculada. Confira os campos destacados."),
        ["safety_questionnaire_required"] = (
            "Please complete the short health and safety questions first. They help us make sure automated suggestions are appropriate for you.",
            "Responda primeiro às perguntas rápidas de saúde e segurança. Elas ajudam a garantir que as sugestões automáticas sejam adequadas para você."),
        ["referral_under_minimum_age"] = (
            "Luma doesn't create automated calorie targets for people under {minimumAge}. Growing bodies have different needs — a doctor or registered dietitian can give personal advice.",
            "A Luma não cria metas calóricas automáticas para menores de {minimumAge} anos. O corpo em crescimento tem necessidades diferentes — um médico ou nutricionista pode orientar você."),
        ["referral_flag_pregnant"] = (
            "During pregnancy, energy and nutrient needs change and are best set with your healthcare team, so no automated calorie target is shown.",
            "Na gestação, as necessidades de energia e nutrientes mudam e devem ser definidas com sua equipe de saúde, por isso nenhuma meta calórica automática é exibida."),
        ["referral_flag_breastfeeding"] = (
            "While breastfeeding, energy needs are higher and individual, so no automated calorie target is shown.",
            "Durante a amamentação, as necessidades de energia são maiores e individuais, por isso nenhuma meta calórica automática é exibida."),
        ["referral_flag_eating_disorder_history"] = (
            "Because you mentioned a history of an eating disorder, Luma won't set calorie targets. You deserve support from a professional who knows your history.",
            "Como você mencionou histórico de transtorno alimentar, a Luma não define metas calóricas. Você merece o apoio de um profissional que conheça sua história."),
        ["referral_flag_diabetes_on_glucose_lowering_medication"] = (
            "Changing how much you eat can affect diabetes medication, so calorie targets should be set with your care team.",
            "Mudar a quantidade que você come pode afetar a medicação para diabetes, por isso as metas devem ser definidas com sua equipe de saúde."),
        ["referral_flag_chronic_kidney_disease"] = (
            "Kidney conditions often need specific protein and nutrient limits, so targets should be set with your care team.",
            "Condições renais costumam exigir limites específicos de proteína e nutrientes, por isso as metas devem ser definidas com sua equipe de saúde."),
        ["referral_flag_recent_bariatric_surgery"] = (
            "After bariatric surgery, nutrition follows a specific clinical plan, so Luma won't set calorie targets.",
            "Após a cirurgia bariátrica, a alimentação segue um plano clínico específico, por isso a Luma não define metas calóricas."),
        ["referral_flag_other_condition_requiring_individual_care"] = (
            "You mentioned a condition that needs individual nutrition care, so no automated calorie target is shown.",
            "Você mencionou uma condição que exige cuidado nutricional individual, por isso nenhuma meta calórica automática é exibida."),
        ["referral_general_guidance"] = (
            "You can still use Luma to log meals, notice patterns and build habits. A doctor or registered dietitian can help you set targets that fit you.",
            "Você ainda pode usar a Luma para registrar refeições, perceber padrões e criar hábitos. Um médico ou nutricionista pode ajudar a definir metas adequadas para você."),
        ["referral_low_bmi_weight_loss"] = (
            "Your current weight is already in or below the lower part of the typical range for your height, so Luma won't suggest a weight-loss target.",
            "Seu peso atual já está na faixa mais baixa (ou abaixo) do habitual para sua altura, por isso a Luma não sugere uma meta de perda de peso."),
        ["referral_target_weight_below_healthy_range"] = (
            "The goal weight entered is below the typical healthy range for your height, so Luma won't create a weight-loss plan towards it.",
            "O peso desejado está abaixo da faixa saudável habitual para sua altura, por isso a Luma não cria um plano de perda de peso para ele."),
        ["referral_age_weight_loss"] = (
            "Above {maximumAge}, weight loss is best planned with a professional who can protect muscle and bone health.",
            "Acima de {maximumAge} anos, a perda de peso deve ser planejada com um profissional que proteja a saúde dos músculos e ossos."),
        ["insufficient_data_for_energy_estimate"] = (
            "To estimate your energy needs, Luma still needs your {fields}.",
            "Para estimar suas necessidades de energia, a Luma ainda precisa de: {fields}."),
        ["physiological_profile_needed_for_equation"] = (
            "The estimation equation uses a calculation profile (male or female physiology). It's optional — without it we won't guess, and we'll show guidance that doesn't rely on calories.",
            "A equação de estimativa usa um perfil de cálculo (fisiologia masculina ou feminina). É opcional — sem ele não fazemos suposições e mostramos orientações que não dependem de calorias."),
        ["non_calorie_guidance"] = (
            "Meanwhile, you can focus on regular meals, plenty of vegetables, fruit and whole grains, a protein source at each meal, and noticing hunger and fullness.",
            "Enquanto isso, você pode focar em refeições regulares, bastante verdura, legumes, frutas e grãos integrais, uma fonte de proteína em cada refeição e em perceber fome e saciedade."),
        ["bmr_estimate"] = (
            "Your estimated resting energy use (BMR) is about {bmr} kcal/day. This is an estimate of what your body uses at rest — it is not an eating target.",
            "Seu gasto de energia estimado em repouso (TMB) é de cerca de {bmr} kcal/dia. É uma estimativa do que o corpo usa em repouso — não é uma meta de consumo."),
        ["tdee_estimate"] = (
            "Including your activity level (factor {factor}), your estimated daily energy use is about {tdee} kcal/day.",
            "Considerando seu nível de atividade (fator {factor}), seu gasto diário estimado é de cerca de {tdee} kcal/dia."),
        ["goal_gradual_deficit"] = (
            "For gradual, sustainable weight loss, the target is about {deficit} kcal below your estimated daily use.",
            "Para uma perda de peso gradual e sustentável, a meta fica cerca de {deficit} kcal abaixo do seu gasto diário estimado."),
        ["goal_recomposition"] = (
            "To lose fat while keeping or building muscle, the target is only about {deficit} kcal below your estimated daily use — a smaller gap than for weight loss, so you have energy to train.",
            "Para perder gordura mantendo ou ganhando músculo, a meta fica só cerca de {deficit} kcal abaixo do seu gasto diário estimado — menos do que para perder peso, para você ter energia para treinar."),
        ["recomposition_strength_training"] = (
            "This works best with strength training 2–3 times a week. Your weight may change slowly or stay the same while your body changes: measurements like your waist show progress better than the scale.",
            "Isso funciona melhor com musculação 2 a 3 vezes por semana. Seu peso pode mudar devagar ou ficar igual enquanto o corpo muda: medidas como a cintura mostram o progresso melhor do que a balança."),
        ["fat_minimum_per_kg"] = (
            "Fat is kept at {fat} g or more ({perKg} g per kg) — your body needs some fat every day, even when eating less.",
            "A gordura fica em {fat} g ou mais ({perKg} g por kg) — o corpo precisa de um pouco de gordura todos os dias, mesmo comendo menos."),
        ["protein_recomposition"] = (
            "Because your goal is to keep and build muscle, protein starts at {perKg} g/kg, the top of the range Luma uses.",
            "Como seu objetivo é manter e ganhar músculo, a proteína começa em {perKg} g/kg, o topo da faixa que a Luma usa."),
        ["review_recomposition_weight_steady"] = (
            "Your weight is changing slowly, which is expected when you're building muscle and losing fat. No change to your target — keep an eye on your waist measurement and how your clothes fit.",
            "Seu peso está mudando devagar, o que é esperado quando você ganha músculo e perde gordura. Sem mudança na meta — acompanhe a medida da cintura e como as roupas servem."),
        ["goal_gradual_surplus"] = (
            "For gradual weight gain, the target is about {surplus} kcal above your estimated daily use.",
            "Para um ganho de peso gradual, a meta fica cerca de {surplus} kcal acima do seu gasto diário estimado."),
        ["goal_maintenance"] = (
            "Your target is set around your estimated daily use to help keep your weight steady.",
            "Sua meta fica próxima do seu gasto diário estimado, para ajudar a manter o peso estável."),
        ["goal_habits_maintenance"] = (
            "Your goal is better eating habits, so the target is set around your estimated daily use — no deficit.",
            "Seu objetivo é melhorar os hábitos, então a meta fica próxima do seu gasto diário estimado — sem déficit."),
        ["review_adjustment_applied"] = (
            "It includes a {adjustment} kcal change you accepted in a progress review.",
            "Inclui um ajuste de {adjustment} kcal que você aceitou em uma revisão de progresso."),
        ["no_safe_deficit_available"] = (
            "Your estimated daily use is already close to the minimum Luma will suggest, so the target is set at maintenance. A dietitian can help if you'd like to explore weight loss safely.",
            "Seu gasto diário estimado já está próximo do mínimo que a Luma sugere, por isso a meta fica na manutenção. Um nutricionista pode ajudar se você quiser buscar perda de peso com segurança."),
        ["safety_floor_applied"] = (
            "The target was kept at {floor} kcal or above, the minimum Luma will suggest for you.",
            "A meta foi mantida em {floor} kcal ou mais, o mínimo que a Luma sugere para você."),
        ["range_is_flexibility_not_goal"] = (
            "Anywhere from {min} to {max} kcal is a good day. The range is there for flexibility — there's no need to eat more to reach the top of it.",
            "Qualquer valor entre {min} e {max} kcal é um bom dia. A faixa existe para dar flexibilidade — não é preciso comer mais para chegar ao limite superior."),
        ["protein_uses_adjusted_weight"] = (
            "Protein is based on an adjusted reference weight for your height rather than total body weight.",
            "A proteína é calculada com base em um peso de referência ajustado para sua altura, e não no peso total."),
        ["protein_capped_by_energy_share"] = (
            "Protein was limited so it stays within a sensible share of your total energy.",
            "A proteína foi limitada para ficar dentro de uma proporção adequada da energia total."),
        ["fat_reduced_for_minimum_carbohydrate"] = (
            "Fat was reduced slightly so carbohydrate stays at a reference minimum.",
            "A gordura foi um pouco reduzida para que os carboidratos fiquem no mínimo de referência."),
        ["carbohydrate_below_reference_minimum"] = (
            "Carbohydrate is below the usual reference of {minimum} g/day at this calorie level.",
            "Os carboidratos ficam abaixo da referência usual de {minimum} g/dia neste nível de calorias."),
        ["macro_split"] = (
            "Suggested split ({preference}): protein {protein} g ({proteinPerKg} g/kg), fat about {fatPercent}% of energy, carbohydrate {carbohydrate} g including about {fibre} g fibre. You can change the style in settings.",
            "Divisão sugerida ({preference}): proteína {protein} g ({proteinPerKg} g/kg), gordura cerca de {fatPercent}% da energia, carboidratos {carbohydrate} g incluindo cerca de {fibre} g de fibras. Você pode mudar o estilo nas configurações."),
        // --- Balanced Macro Personalization Engine (calculation 1.1.0) ---------------------
        ["protein_reference_weight_current"] = (
            "Protein is based on your current weight ({weight} kg).",
            "A proteína é calculada com base no seu peso atual ({weight} kg)."),
        ["protein_reference_weight_adjusted"] = (
            "Protein is based on an adjusted reference weight for your height ({weight} kg) rather than total body weight.",
            "A proteína é calculada com um peso de referência ajustado para sua altura ({weight} kg), e não com o peso total."),
        ["protein_reference_weight_provided"] = (
            "Protein is based on the reference weight saved in your profile ({weight} kg).",
            "A proteína é calculada com o peso de referência salvo no seu perfil ({weight} kg)."),
        ["protein_older_adult"] = (
            "From age {age}, protein is set a little higher to help protect muscle.",
            "A partir dos {age} anos, a proteína fica um pouco mais alta para ajudar a proteger os músculos."),
        ["protein_exercise"] = (
            "Protein is a little higher because you do {type} exercise about {sessions} times a week.",
            "A proteína está um pouco mais alta porque você faz exercícios ({type}) cerca de {sessions} vezes por semana."),
        ["protein_exercise_frequency_missing"] = (
            "Add how many times a week you exercise if you'd like protein to reflect your training.",
            "Informe quantas vezes por semana você se exercita se quiser que a proteína considere seu treino."),
        ["protein_limited_to_validated_maximum"] = (
            "Protein is kept at {applied} g/kg, the top of the range Luma uses for weight management.",
            "A proteína fica em {applied} g/kg, o limite da faixa que a Luma usa para controle de peso."),
        ["protein_review_active_user"] = (
            "Because you train regularly, up to {suggested} g/kg of protein could suit you. Luma uses {applied} g/kg unless a professional reviews a higher amount with you.",
            "Como você treina com regularidade, até {suggested} g/kg de proteína pode ser adequado. A Luma usa {applied} g/kg, a menos que um profissional avalie uma quantidade maior com você."),
        ["carbohydrate_below_reference"] = (
            "At this calorie level, carbohydrate would be about {percent}% of energy, below the usual reference of {min}–{max}%.",
            "Neste nível de calorias, os carboidratos ficariam em cerca de {percent}% da energia, abaixo da referência usual de {min}–{max}%."),
        ["carbohydrate_above_reference"] = (
            "At this calorie level, carbohydrate would be about {percent}% of energy, above the usual reference of {min}–{max}%.",
            "Neste nível de calorias, os carboidratos ficariam em cerca de {percent}% da energia, acima da referência usual de {min}–{max}%."),
        ["macro_alternative_fat"] = (
            "To stay closer to the reference, fat was changed from about {from}% to {to}% of energy (still within the usual range).",
            "Para ficar mais perto da referência, a gordura passou de cerca de {from}% para {to}% da energia (ainda dentro da faixa usual)."),
        ["macro_alternative_protein"] = (
            "To stay closer to the reference, protein was changed from {from} to {to} g/kg (still within the usual range).",
            "Para ficar mais perto da referência, a proteína passou de {from} para {to} g/kg (ainda dentro da faixa usual)."),
        ["macros_non_prescriptive"] = (
            "These protein, fat and carbohydrate amounts are shown as a reference only, not as targets. A registered dietitian can help set amounts that fit you.",
            "Estas quantidades de proteína, gordura e carboidratos são apenas uma referência, não metas. Um nutricionista pode ajudar a definir quantidades adequadas para você."),
        ["macro_strategy_requires_premium"] = (
            "You chose the {preference} style, which is part of Premium. Until then your protein, fat and carbohydrates use the Balanced style.",
            "Você escolheu o estilo {preference}, que faz parte do Premium. Até lá, sua proteína, gordura e carboidratos seguem o estilo Equilibrado."),
        ["fibre_target"] = (
            "Aim for about {fibre} g of fibre a day from vegetables, fruit, beans and whole grains.",
            "Procure consumir cerca de {fibre} g de fibras por dia, vindas de verduras, legumes, frutas, feijões e grãos integrais."),
        ["balanced_macro_split"] = (
            "Suggested split ({preference}): protein {protein} g ({proteinPerKg} g/kg of {referenceWeight} kg), fat {fat} g (about {fatPercent}% of energy), carbohydrate {carbohydrate} g (about {carbohydratePercent}%). You can change the style in settings.",
            "Divisão sugerida ({preference}): proteína {protein} g ({proteinPerKg} g/kg de {referenceWeight} kg), gordura {fat} g (cerca de {fatPercent}% da energia), carboidratos {carbohydrate} g (cerca de {carbohydratePercent}%). Você pode mudar o estilo nas configurações."),
        ["estimates_disclaimer"] = (
            "All numbers are estimates from population equations. Your real needs may differ, which is why Luma reviews your trend over several weeks.",
            "Todos os valores são estimativas baseadas em equações populacionais. Suas necessidades reais podem ser diferentes, por isso a Luma revisa sua tendência ao longo de várias semanas."),
        ["rules_pending_clinical_review"] = (
            "These calculation rules are awaiting professional clinical review.",
            "Estas regras de cálculo aguardam revisão clínica profissional."),

        // --- Weekly review ----------------------------------------------------------
        ["review_summary"] = (
            "This review looked at {weeks} week(s). {consistentWeeks} recent week(s) had enough weigh-ins and food logs, and your diary covered about {diaryPercent}% of days.",
            "Esta revisão considerou {weeks} semana(s). {consistentWeeks} semana(s) recente(s) tiveram pesagens e registros suficientes, e seu diário cobriu cerca de {diaryPercent}% dos dias."),
        ["review_trend"] = (
            "Your weight trend is about {trend} kg per week.",
            "Sua tendência de peso é de cerca de {trend} kg por semana."),
        ["review_trend_not_single_weigh_in"] = (
            "Luma looks at the trend across weeks, not any single weigh-in — day-to-day changes are mostly water and are completely normal.",
            "A Luma observa a tendência ao longo das semanas, e não uma pesagem isolada — variações diárias são principalmente água e são normais."),
        ["review_outliers_excluded"] = (
            "{count} weigh-in(s) looked very different from the rest and weren't used. You can check or correct them in your weight log.",
            "{count} pesagem(ns) pareceu(ram) muito diferente(s) das demais e não foi(ram) usada(s). Você pode conferir ou corrigir no seu registro de peso."),
        ["review_no_automated_target"] = (
            "There's no automated calorie target to review right now, so this summary is just for your information.",
            "No momento não há meta calórica automática para revisar, então este resumo é apenas informativo."),
        ["review_need_more_data"] = (
            "Luma needs {required} consistent weeks before suggesting any change (you have {have} so far). Keep logging when you can — there's no rush.",
            "A Luma precisa de {required} semanas consistentes antes de sugerir qualquer mudança (até agora são {have}). Continue registrando quando puder — sem pressa."),
        ["review_target_weight_reached"] = (
            "You've reached your goal weight. It may be a good time to switch to a maintenance goal — you can do that in your profile.",
            "Você chegou ao seu peso desejado. Pode ser um bom momento para mudar para um objetivo de manutenção — isso pode ser feito no seu perfil."),
        ["review_losing_faster_than_intended"] = (
            "You're losing weight faster than Luma intends for a sustainable pace, so a small increase is suggested.",
            "Você está perdendo peso mais rápido do que o ritmo sustentável que a Luma pretende, por isso sugerimos um pequeno aumento."),
        ["review_gaining_faster_than_intended"] = (
            "Weight is going up faster than intended, so a small decrease is suggested.",
            "O peso está subindo mais rápido do que o previsto, por isso sugerimos uma pequena redução."),
        ["review_slower_than_expected"] = (
            "Progress over the last few weeks has been slower than the estimate expected. Estimates are often off for individuals, so a small change is suggested.",
            "O progresso nas últimas semanas foi mais lento do que a estimativa previa. Estimativas costumam variar de pessoa para pessoa, por isso sugerimos uma pequena mudança."),
        ["review_maintenance_drifting_up"] = (
            "Your weight has been drifting up a little over several weeks, so a small adjustment is suggested.",
            "Seu peso vem subindo um pouco ao longo de várias semanas, por isso sugerimos um pequeno ajuste."),
        ["review_maintenance_drifting_down"] = (
            "Your weight has been drifting down over several weeks, so a small increase is suggested.",
            "Seu peso vem caindo ao longo de várias semanas, por isso sugerimos um pequeno aumento."),
        ["review_low_wellbeing_no_reduction"] = (
            "You've reported low energy, hunger or mood lately, so Luma won't suggest eating less. If this continues, consider talking to a health professional.",
            "Você relatou pouca energia, fome ou humor baixo recentemente, por isso a Luma não vai sugerir comer menos. Se isso continuar, considere conversar com um profissional de saúde."),
        ["review_on_track"] = (
            "Your trend is in line with your goal. No change is needed.",
            "Sua tendência está de acordo com seu objetivo. Nenhuma mudança é necessária."),
        ["review_adjustment_blocked_by_safety"] = (
            "A change was considered but would go past Luma's safety limits, so your target stays the same.",
            "Uma mudança foi considerada, mas ultrapassaria os limites de segurança da Luma, por isso sua meta continua a mesma."),
        ["review_proposal"] = (
            "Suggested change: {from} → {to} kcal/day ({delta} kcal).",
            "Mudança sugerida: {from} → {to} kcal/dia ({delta} kcal)."),
        // --- Intermittent fasting ------------------------------------------------------
        ["fasting_needs_age"] = (
            "Please add your date of birth so Luma can check whether fasting is appropriate for you.",
            "Informe sua data de nascimento para que a Luma verifique se o jejum é adequado para você."),
        ["fasting_not_under_age"] = (
            "Fasting schedules aren't offered under {minimumAge}. Regular meals support growth and energy.",
            "Os horários de jejum não são oferecidos para menores de {minimumAge} anos. Refeições regulares apoiam o crescimento e a energia."),
        ["fasting_not_older_age"] = (
            "Above {maximumAge}, fasting is best planned with a health professional.",
            "Acima de {maximumAge} anos, o jejum deve ser planejado com um profissional de saúde."),
        ["fasting_not_flag_pregnant"] = (
            "Fasting isn't recommended during pregnancy.",
            "O jejum não é recomendado durante a gestação."),
        ["fasting_not_flag_breastfeeding"] = (
            "Fasting isn't recommended while breastfeeding.",
            "O jejum não é recomendado durante a amamentação."),
        ["fasting_not_flag_eating_disorder_history"] = (
            "Because of your eating disorder history, Luma doesn't offer fasting schedules. Regular, flexible eating is the kinder choice.",
            "Por causa do seu histórico de transtorno alimentar, a Luma não oferece horários de jejum. Comer de forma regular e flexível é a escolha mais gentil."),
        ["fasting_not_flag_diabetes_on_glucose_lowering_medication"] = (
            "Fasting while taking diabetes medication can cause low blood sugar, so it needs to be planned with your care team.",
            "Fazer jejum usando medicação para diabetes pode causar hipoglicemia, por isso precisa ser planejado com sua equipe de saúde."),
        ["fasting_not_flag_chronic_kidney_disease"] = (
            "With a kidney condition, fasting should be planned with your care team.",
            "Com uma condição renal, o jejum deve ser planejado com sua equipe de saúde."),
        ["fasting_not_flag_recent_bariatric_surgery"] = (
            "After bariatric surgery, eating follows a clinical plan, so fasting isn't offered.",
            "Após a cirurgia bariátrica, a alimentação segue um plano clínico, por isso o jejum não é oferecido."),
        ["fasting_not_flag_other_condition_requiring_individual_care"] = (
            "You mentioned a condition that needs individual nutrition care, so fasting isn't offered.",
            "Você mencionou uma condição que exige cuidado nutricional individual, por isso o jejum não é oferecido."),
        ["fasting_not_low_bmi"] = (
            "Your weight is already in the lower part of the typical range for your height, so fasting isn't offered.",
            "Seu peso já está na faixa mais baixa do habitual para sua altura, por isso o jejum não é oferecido."),
        ["fasting_professional_guidance"] = (
            "You can keep using Luma to log meals and build habits. A doctor or registered dietitian can advise you on meal timing.",
            "Você pode continuar usando a Luma para registrar refeições e criar hábitos. Um médico ou nutricionista pode orientar sobre os horários das refeições."),
        ["fasting_eligible_info"] = (
            "You can choose a fasting schedule of up to {maxHours} hours. It's optional, it doesn't change your calorie targets, and ending a fast early is always fine — listen to your body.",
            "Você pode escolher um horário de jejum de até {maxHours} horas. É opcional, não muda suas metas de calorias, e encerrar o jejum antes é sempre permitido — ouça seu corpo."),

        // --- Progress reports (neutral: no period is ever a failure) ---------------------
        ["report_no_food_logged"] = (
            "No meals were logged in this period. That's fine: any day you log helps, and you can start again today.",
            "Nenhuma refeição foi registrada neste período. Tudo bem: cada dia registrado ajuda, e você pode recomeçar hoje."),
        ["report_days_logged"] = (
            "You logged food on {logged} of {days} days.",
            "Você registrou refeições em {logged} de {days} dias."),
        ["report_days_in_range"] = (
            "{count} day(s) landed within your flexible calorie range.",
            "{count} dia(s) ficaram dentro da sua faixa flexível de calorias."),
        ["report_protein_near_target"] = (
            "Your protein was close to your target on average. Nice and steady.",
            "Sua proteína ficou perto da meta, em média. Constante e tranquilo."),
        ["report_protein_tip"] = (
            "Protein was below your target on average. Adding a protein food to one more meal is an easy step.",
            "A proteína ficou abaixo da meta, em média. Incluir uma fonte de proteína em mais uma refeição é um passo fácil."),
        ["report_fibre_tip"] = (
            "Fibre was on the low side. Beans, vegetables, fruit and whole grains all help.",
            "As fibras ficaram baixas. Feijão, legumes, frutas e grãos integrais ajudam."),
        ["report_no_weigh_ins"] = (
            "No weigh-ins this period. Once a week, in the same conditions, is plenty.",
            "Nenhuma pesagem neste período. Uma vez por semana, nas mesmas condições, já basta."),
        ["report_one_weigh_in"] = (
            "One weigh-in can't show a change on its own. The trend appears over a few weeks.",
            "Uma pesagem sozinha não mostra mudança. A tendência aparece ao longo de algumas semanas."),
        ["report_weight_is_a_trend"] = (
            "Day-to-day weight goes up and down, mostly with water. Look at the trend, not one number.",
            "O peso sobe e desce no dia a dia, principalmente por causa de água. Observe a tendência, não um número."),
        ["report_activity"] = (
            "You recorded {minutes} minutes of activity on {days} day(s).",
            "Você registrou {minutes} minutos de atividade em {days} dia(s)."),
        ["report_activity_none"] = (
            "No activity was recorded. Short walks count too.",
            "Nenhuma atividade foi registrada. Caminhadas curtas também contam."),
        ["report_sleep_tip"] = (
            "You slept under 7 hours on average. Tired days are often hungrier days.",
            "Você dormiu menos de 7 horas, em média. Dias cansados costumam ser dias de mais fome."),
        ["report_waist_down"] = (
            "Your waist measurement went down. Progress isn't only on the scale.",
            "Sua medida de cintura diminuiu. O progresso não aparece só na balança."),
        ["report_lessons"] = (
            "You finished {count} Academy lesson(s).",
            "Você concluiu {count} lição(ões) da Academy."),

        ["review_requires_confirmation"] = (
            "Nothing changes unless you accept it.",
            "Nada muda a menos que você aceite."),
    };

    public static string Render(ExplanationItem item, string language)
    {
        if (!Templates.TryGetValue(item.Code, out var t))
        {
            return item.Code;
        }

        var pt = IsPortuguese(language);
        var template = pt ? t.Pt : t.En;
        return Placeholder().Replace(template, m =>
        {
            var key = m.Groups[1].Value;
            if (!item.Parameters.TryGetValue(key, out var v)) return m.Value;
            if (key == "fields") return FieldList(v, pt);
            return ValueLabels.TryGetValue((key, v), out var label) ? (pt ? label.Pt : label.En) : v;
        });
    }

    /// <summary>Enum values passed as parameters (stored as their C# names) shown in the reader's language.</summary>
    private static readonly Dictionary<(string Key, string Value), (string En, string Pt)> ValueLabels = new()
    {
        [("preference", nameof(MacroPreference.Balanced))] = ("Balanced", "Equilibrado"),
        [("preference", nameof(MacroPreference.HigherProtein))] = ("Higher protein", "Mais proteína"),
        [("preference", nameof(MacroPreference.LowerCarbohydrate))] = ("Lower carbohydrate", "Menos carboidrato"),
        [("preference", nameof(MacroPreference.HigherCarbohydrate))] = ("Higher carbohydrate", "Mais carboidrato"),
        [("type", nameof(ExerciseType.Endurance))] = ("endurance", "aeróbico"),
        [("type", nameof(ExerciseType.Strength))] = ("strength", "musculação"),
        [("type", nameof(ExerciseType.Mixed))] = ("mixed", "misto"),
    };

    /// <summary>Profile field codes as the person sees them on the form.</summary>
    private static readonly Dictionary<string, (string En, string Pt)> FieldLabels = new()
    {
        ["dateOfBirth"] = ("date of birth", "data de nascimento"),
        ["height"] = ("height", "altura"),
        ["currentWeight"] = ("current weight", "peso atual"),
        ["physiologicalCalculationProfile"] = ("calculation profile", "perfil de cálculo"),
        ["activityLevel"] = ("activity level", "nível de atividade"),
        ["primaryGoal"] = ("main goal", "objetivo principal"),
    };

    /// <summary>"dateOfBirth,height,primaryGoal" → "date of birth, height and main goal". Unknown codes are left out, never shown raw.</summary>
    internal static string FieldList(string codes, bool pt)
    {
        var names = codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(FieldLabels.ContainsKey)
            .Select(c => pt ? FieldLabels[c].Pt : FieldLabels[c].En)
            .ToList();
        return names.Count <= 1 ? string.Concat(names) : $"{string.Join(", ", names[..^1])} {(pt ? "e" : "and")} {names[^1]}";
    }

    public static IReadOnlyList<string> RenderAll(IEnumerable<ExplanationItem> items, string language) =>
        items.Select(i => Render(i, language)).ToList();

    public static bool HasTemplate(string code) => Templates.ContainsKey(code);

    public static bool IsPortuguese(string? language) => language?.StartsWith("pt", StringComparison.OrdinalIgnoreCase) == true;

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
