using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    void PilotInsertSummary(object sender,RoutedEventArgs e)
    {
        if(simulation is null)
        {
            PilotQuestion.Text="Analyzuj bezpečnosť aktuálneho nastavenia 3D tlače. G-code ešte nebol simulovaný v B3D.";
            return;
        }
        var summary=$"B3D local simulation summary:\n"+
            $"Lines: {simulation.Lines}\nMoves: {simulation.Moves.Count}\n"+
            $"Estimated seconds excluding heat-up: {simulation.Seconds:0.##}\n"+
            $"Events: {simulation.Events.Count}\nWarnings: {simulation.Warnings.Count}\n"+
            string.Join("\n",simulation.Warnings.Take(15));
        PilotQuestion.Text=summary+"\n\nVysvetli riziká a čo mám pred tlačou skontrolovať.";
    }

    async void PilotSend(object sender,RoutedEventArgs e)
    {
        var question=PilotQuestion.Text.Trim();
        if(question.Length==0){MessageBox.Show("Napíš otázku pre B3D Pilot.");return;}
        if(question.Length>20000){MessageBox.Show("Otázka je príliš dlhá. Limit je 20 000 znakov.");return;}

        if(!Uri.TryCreate(PilotEndpoint.Text.Trim(),UriKind.Absolute,out var uri))
        {MessageBox.Show("Neplatný Pilot endpoint.");return;}
        bool local=uri.IsLoopback || uri.Host.Equals("localhost",StringComparison.OrdinalIgnoreCase);
        if(uri.Scheme!="https" && !(local && uri.Scheme=="http"))
        {MessageBox.Show("Pilot povoľuje HTTPS alebo HTTP iba pre localhost.");return;}

        var model=PilotModel.Text.Trim();
        if(model.Length==0){MessageBox.Show("Zadaj model/provider deployment.");return;}

        PilotSendButton.IsEnabled=false;
        PilotResponse.Text="Pilot pracuje...";
        try
        {
            using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(90)};
            var key=PilotKey.Password.Trim();
            if(key.Length>0)
            {
                if(PilotProvider.SelectedIndex==1)
                    client.DefaultRequestHeaders.TryAddWithoutValidation("api-key",key);
                else
                    client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",key);
            }

            var payload=new {
                model,
                messages=new object[]{
                    new {role="system",content=
                        "You are B3D Pilot, a cautious additive-manufacturing assistant inside B3D SmartPrint Studio. "+
                        "Explain uncertainty and compatibility limits. Never claim a printer/material/profile is verified unless the supplied data says so. "+
                        "Never claim to have started a printer or changed a file. Reply in the user's language."},
                    new {role="user",content=question}
                },
                temperature=0.2
            };
            using var body=new StringContent(JsonSerializer.Serialize(payload),Encoding.UTF8,"application/json");
            using var response=await client.PostAsync(uri,body);
            var text=await response.Content.ReadAsStringAsync();
            if(!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"HTTP {(int)response.StatusCode}: {text[..Math.Min(text.Length,500)]}");

            using var json=JsonDocument.Parse(text);
            if(!json.RootElement.TryGetProperty("choices",out var choices)||choices.ValueKind!=JsonValueKind.Array||choices.GetArrayLength()==0)
                throw new InvalidOperationException("Provider nevrátil OpenAI-compatible choices[].");
            var message=choices[0].GetProperty("message");
            PilotResponse.Text=message.TryGetProperty("content",out var content)
                ? content.GetString()??"Prázdna odpoveď."
                :"Provider nevrátil message.content.";
        }
        catch(Exception ex){PilotResponse.Text="Pilot nie je dostupný: "+ex.Message;}
        finally{PilotSendButton.IsEnabled=true;}
    }

    void PilotCopy(object sender,RoutedEventArgs e)
    {
        if(!string.IsNullOrWhiteSpace(PilotResponse.Text))Clipboard.SetText(PilotResponse.Text);
    }
}
